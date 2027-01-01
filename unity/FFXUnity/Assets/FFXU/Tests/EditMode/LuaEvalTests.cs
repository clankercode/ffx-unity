// FFXU (lane B530, lua-eval): the throwaway eval environment's JSON encoding, release gate,
// budget kill, multi-frame scripts and the memory-write boundary rule, without the game.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using FFXU.Modding;
using FFXU.Runtime;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class LuaEvalTests
    {
        private string _dir;
        private EvalServices _services;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-eval-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new EvalServices();
        }

        [TearDown]
        public void RemoveFolder()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private ModHost Host() => new ModHost(_services, new ModState { Map = 7, MapName = "Besaid", Update = 1 },
            _ => null, () => 0);

        // ---- JSON encoding ------------------------------------------------------------------------------------------

        [Test]
        public void JsonScalarsAndTuples()
        {
            var script = new Script();
            Assert.That(EvalJson.ToJson(DynValue.Nil, script), Is.EqualTo("null"));
            Assert.That(EvalJson.ToJson(DynValue.True, script), Is.EqualTo("true"));
            Assert.That(EvalJson.ToJson(DynValue.NewNumber(3), script), Is.EqualTo("3"));
            Assert.That(EvalJson.ToJson(DynValue.NewNumber(2.5), script), Is.EqualTo("2.5"));
            Assert.That(EvalJson.ToJson(DynValue.NewString("a\"b\n"), script), Is.EqualTo("\"a\\\"b\\n\""));
            var tuple = DynValue.NewTuple(new[] { DynValue.NewNumber(1), DynValue.NewString("x") });
            Assert.That(EvalJson.ToJson(tuple, script), Is.EqualTo("[1,\"x\"]"));
        }

        [Test]
        public void JsonNestedTablesCyclesAndCaps()
        {
            var script = new Script();
            var inner = new Table(script);
            inner.Set("hp", DynValue.NewNumber(9));
            var t = new Table(script);
            t.Set("party", DynValue.NewTable(script, DynValue.NewTable(inner)));
            t.Set("self", DynValue.NewTable(t));
            string json = EvalJson.ToJson(DynValue.NewTable(t), script);
            StringAssert.Contains("\"party\":[{\"hp\":9}]", json);
            StringAssert.Contains("\"<cycle>\"", json);

            var big = new Table(script);
            for (int i = 1; i <= 200; i++) big.Set(i, DynValue.NewNumber(i));
            string capped = EvalJson.ToJson(DynValue.NewTable(big), script);
            StringAssert.Contains("\"<truncated>\"", capped);
        }

        // ---- release gate -------------------------------------------------------------------------------------------

        [Test]
        public void ReleaseGateRefusesWithoutDevBuild()
        {
            Assert.That(LuaEvalGate.Enabled(false, true), Is.False);
            Assert.That(LuaEvalGate.Enabled(true, true), Is.True);
            Assert.That(LuaEvalGate.Enabled(true, false), Is.False);
            Assert.That(LuaEvalGate.Refusal(false, true), Does.Contain("development builds"));
        }

        // ---- budget kill --------------------------------------------------------------------------------------------

        [Test]
        public void BudgetKillStopsRunawayScript()
        {
            var host = Host();
            var session = new EvalSession(host, new EvalMemory((_, __) => { throw new Exception("no memory here"); }));
            var r = session.Run("while true do end", 50, 1);
            Assert.That(r.Ok, Is.False);
            StringAssert.Contains("budget", r.Error.ToLowerInvariant());
            Assert.That(_services.Errors.Count, Is.EqualTo(0), "an eval error stops no mod and raises no toast");

            // The stop says where the loop is and the stack it was stopped on, like any other error.
            var stopped = session.Run("local function spin() while true do end end\nlocal x = spin()\nreturn x", 50, 1000);
            Assert.That(stopped.Ok, Is.False);
            StringAssert.StartsWith("eval:(1,", stopped.Error, "the position of the loop");
            StringAssert.Contains("budget", stopped.Error);
            StringAssert.Contains("stack traceback:", stopped.Traceback);
            string[] frames = Frames(stopped.Traceback);
            Assert.That(frames.Length, Is.EqualTo(2), "spin and the chunk: one line a frame\n" + stopped.Traceback);
            StringAssert.IsMatch(@"^\teval:\(1,\d+(?:-\d+)?\): in function 'spin \(local\)'$", frames[0], "the loop's own frame, where the loop is");
            StringAssert.IsMatch(@"^\teval:\(2,\d+(?:-\d+)?\): in main chunk$", frames[1], "the chunk, at its call");
        }

        /// <summary>
        /// The frame lines of a traceback: those under "stack traceback:", a frame each, placed
        /// ("\teval:(l,c): in ...") or only named ("\tin ..."); the "... (N more)" line is not a frame.
        /// </summary>
        private static string[] Frames(string traceback) =>
            traceback.Split('\n').SkipWhile(l => l != "stack traceback:").Skip(1)
                .Where(l => l.StartsWith("\t", StringComparison.Ordinal) && !l.StartsWith("\t... (", StringComparison.Ordinal))
                .ToArray();

        // ---- multi-frame scripts ------------------------------------------------------------------------------------

        [Test]
        public void MultiFrameScriptWaitsUntilCondition()
        {
            var state = new ModState { Map = 7, MapName = "Besaid", Update = 1 };
            var host = new ModHost(_services, state, _ => null, () => 0);
            var session = new EvalSession(host, new EvalMemory((_, __) => { throw new Exception("no memory here"); }));
            int steps = 0;
            var r = session.Run(
                "ffxu.dev.wait_until(function() return ffxu.state.update >= 3 end)\nreturn ffxu.state.update",
                200, 10000, frames: 10, stepFrame: () => { steps++; state.Update++; });
            Assert.That(steps, Is.EqualTo(2), "two frames stepped before the condition held");
            Assert.That(r.ValueJson, Is.EqualTo("3"));
            Assert.That(r.Ok, Is.True, r.Error);
            Assert.That(r.Frames, Is.GreaterThanOrEqualTo(3));
        }

        [Test]
        public void EvalEnvHasFullApiButNoStoreOrToast()
        {
            var host = Host();
            var session = new EvalSession(host, new EvalMemory((_, __) => { throw new Exception("no memory here"); }));
            var r = session.Run(
                "print('hello-eval')\nlocal ok = ffxu.request.speed(2)\nreturn {api = ffxu.api, has_store = ffxu.store ~= nil, toast_gone = ffxu.ui.toast('x') == nil, speed = ok}",
                200, 1);
            Assert.That(r.Ok, Is.True, r.Error);
            StringAssert.Contains("\"toast_gone\":true", r.ValueJson);
            StringAssert.Contains("\"has_store\":false", r.ValueJson);
            Assert.That(r.Log.Count, Is.GreaterThan(0));
            Assert.That(host.Mods.Count, Is.EqualTo(0), "eval is not a mod");
        }

        // ---- memory write boundary ----------------------------------------------------------------------------------

        [Test]
        public void WriteOutsideFrameBoundaryIsRefused()
        {
            var mem = new EvalMemory((_, __) => new byte[] { 1, 2, 3, 4 });
            var session = new EvalSession(Host(), mem);
            Assert.That(mem.AtBoundary, Is.False);
            Assert.That(() => mem.WriteU32(0x1000, 7), Throws.Exception);
            var r = session.Run("return ffxu.dev.u8(0x1000)", 200, 1);
            Assert.That(r.Ok, Is.True, r.Error);
            Assert.That(r.ValueJson, Is.EqualTo("1"));
        }

        // ---- review (B530): what a call leaves behind, and what it answers ---------------------------------------

        [Test]
        public void CallReleasesWhatItsScriptAskedTheHostFor()
        {
            var session = new EvalSession(Host(), new EvalMemory((_, __) => { throw new Exception("no memory here"); }));
            var r = session.Run("ffxu.request.pause(true)\nreturn ffxu.request.pause(true)", 200, 1000);
            Assert.That(r.Ok, Is.True, r.Error);
            StringAssert.Contains("true", r.ValueJson, "the pause was accepted inside the call");
            Assert.That(_services.Pauses, Is.EqualTo(new[] { "on", "on", "off" }),
                "a call ends like a stopped mod: what its script asked for is released again");
        }

        [Test]
        public void ScriptWithoutReturnValueAnswersNull()
        {
            var session = new EvalSession(Host(), new EvalMemory((_, __) => { throw new Exception("no memory here"); }));
            var r = session.Run("local x = 1", 200, 1000);
            Assert.That(r.Ok, Is.True, r.Error);
            Assert.That(r.ValueJson, Is.EqualTo("null"), "no return value is null, not an empty list");
        }

        [Test]
        public void WaitUntilTimeoutNamesTheConditionsError()
        {
            var session = new EvalSession(Host(), new EvalMemory((_, __) => { throw new Exception("no memory here"); }));
            var r = session.Run("ffxu.dev.wait_until(function() error('probe-cond-boom') end)", 200, 40);
            Assert.That(r.Ok, Is.False);
            StringAssert.Contains("timed out", r.Error);
            StringAssert.Contains("probe-cond-boom", r.Error, "a condition that errors says so instead of 'never true'");

            // The error belongs to the wait whose condition raised: a later wait is not blamed for it.
            // Stepped by hand, and its time runs out only in the second wait: on a clock, a pause of the editor's in the
            // first one (a collection is 0.4 s) timed that one out, rightly with its own error.
            var call = session.Begin(
                "local n = 0\n" +
                "ffxu.dev.wait_until(function() n = n + 1; if n == 1 then error('stale-boom') end return true end)\n" +
                "ffxu.dev.wait_until(function() return false end)", 200, 60000);
            session.Step(call);
            session.Step(call);
            StringAssert.Contains("stale-boom", call.LastConditionError, "the first wait's condition raised");
            session.Step(call);
            Assert.That(call.Done, Is.False, "the second wait has begun");
            call.Timeout = 0;
            session.Step(call);
            var later = call.Result;
            Assert.That(call.Done && !later.Ok, Is.True, later.Error);
            StringAssert.Contains("timed out", later.Error);
            StringAssert.DoesNotContain("stale-boom", later.Error, "a stale error of another wait in a later wait's timeout");
        }

        [Test]
        public void EvalScriptsHaveNoEventsAndSaySo()
        {
            var session = new EvalSession(Host(), new EvalMemory((_, __) => { throw new Exception("no memory here"); }));
            var on = session.Run("ffxu.on('update', function() end)\nreturn 1", 200, 1000);
            Assert.That(on.Ok, Is.False, "ffxu.on silently registered a handler nothing would ever fire");
            StringAssert.Contains("no events", on.Error);
            var task = session.Run("ffxu.task(function() end)\nreturn 1", 200, 1000);
            Assert.That(task.Ok, Is.False, "ffxu.task queued work nothing would ever run");
            StringAssert.Contains("no events", task.Error);
        }

        [Test]
        public void ANormalModNeverGetsTheDevTable()
        {
            // The same host and loader a player has. What a mod's sandbox holds is asked in the mod's own
            // script, through what a mod sees: at load, and in its update handler after an eval call on the
            // same host that has ffxu.dev (it is set on the eval Mod alone, and that Mod is never on the
            // host's list).
            string folder = Path.Combine(_dir, "plain-mod");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"),
                "id = \"plain-mod\"\nname = \"Plain\"\nversion = \"1\"\napi = " + ModManifest.CurrentApi + "\n");
            File.WriteAllText(Path.Combine(folder, "main.lua"),
                "local function say(where)\n" +
                "  ffxu.log(where .. ': ffxu=' .. type(ffxu) .. ' dev=' .. type(ffxu.dev))\n" +
                "end\n" +
                "say('load')\n" +
                "ffxu.on('update', function() say('update') end)\n");
            var host = Host();
            host.LoadAll(_dir);
            Assert.That(host.Mods.Count, Is.EqualTo(1), "the mod loaded through the normal loader");
            Assert.That(host.Find("plain-mod").Running, Is.True, host.Find("plain-mod").Error);
            Assert.That(_services.Lines, Has.Some.EqualTo("plain-mod: load: ffxu=table dev=nil"), "no ffxu.dev for a mod");

            var r = NoMemory(host).Run("return type(ffxu.dev) .. ':' .. type(ffxu.dev.wait)", 200, 1000);
            Assert.That(r.Ok, Is.True, r.Error);
            Assert.That(r.ValueJson, Is.EqualTo("\"table:function\""), "the eval call on the same host has it");

            host.Fire(ModEvent.Update);
            Assert.That(host.Find("lua-eval"), Is.Null, "the eval Mod is not a mod on the host");
            Assert.That(host.Mods.Count, Is.EqualTo(1));
            Assert.That(_services.Lines, Has.Some.EqualTo("plain-mod: update: ffxu=table dev=nil"),
                "nor after the call, in a mod's own handler");
            Assert.That(_services.Errors, Is.Empty);
        }

        // ---- review (B530): one slice a frame -------------------------------------------------------------------

        private static EvalSession NoMemory(ModHost host) =>
            new EvalSession(host, new EvalMemory((_, __) => { throw new Exception("no memory here"); }));

        [Test]
        public void CallTakesOneSliceAFrameAndNeverBlocks()
        {
            var session = NoMemory(Host());
            var call = session.Begin("ffxu.dev.wait(3)\nreturn 7", 200, 10000);
            Assert.That(call.Done, Is.False, "beginning only compiles");
            Assert.That(call.Frames, Is.EqualTo(0));
            for (int i = 1; i <= 3; i++)
            {
                session.Step(call);
                Assert.That(call.Done, Is.False, "slice " + i + " let a frame pass and returned");
                Assert.That(call.Frames, Is.EqualTo(i));
            }
            session.Step(call);
            Assert.That(call.Done, Is.True, "the fourth slice resumed the chunk: the wait was three frames");
            Assert.That(call.Result.Ok, Is.True, call.Result.Error);
            Assert.That(call.Result.ValueJson, Is.EqualTo("7"));
            Assert.That(call.Result.Frames, Is.EqualTo(4));
            session.Step(call);
            Assert.That(call.Frames, Is.EqualTo(4), "a finished call takes no more slices");
        }

        [Test]
        public void LaterSlicesSeeTheCurrentHostState()
        {
            var state = new ModState { Map = 7, MapName = "Besaid", Update = 1 };
            var host = new ModHost(_services, state, _ => null, () => 0);
            var session = NoMemory(host);
            var call = session.Begin("local a = ffxu.state.update\nffxu.dev.wait(1)\nreturn a .. ':' .. ffxu.state.update", 200, 10000);
            session.Step(call);
            state.Update = 5; // a frame passed in the game
            session.Step(call);
            Assert.That(call.Result.Ok, Is.True, call.Result.Error);
            Assert.That(call.Result.ValueJson, Is.EqualTo("\"1:5\""), "the state is read again before each later slice");
        }

        [Test]
        public void MemoryWriteWaitsForTheGamesFrameBoundary()
        {
            int writes = 0;
            var mem = new EvalMemory((_, __) => new byte[4], (_, __) => writes++);
            var session = new EvalSession(Host(), mem);
            int outcomes = 0;
            session.TakeWriteResult = () => ++outcomes < 3 ? "" : "eval write: 4 bytes @0x00401000 old=00000000 new=07000000";
            var call = session.Begin("ffxu.dev.write_u32(0x401000, 7)\nreturn 'after'", 200, 10000);
            session.Step(call);
            Assert.That(writes, Is.EqualTo(1), "the write was handed over in the first slice");
            Assert.That(call.Done, Is.False, "the chunk waits for the game thread's boundary");
            session.Step(call);
            session.Step(call);
            Assert.That(call.Done, Is.False, "two slices without an outcome: still waiting, never blocking");
            session.Step(call);
            Assert.That(call.Result.Ok, Is.True, call.Result.Error);
            Assert.That(call.Result.ValueJson, Is.EqualTo("\"after\""));
            Assert.That(call.Result.Frames, Is.EqualTo(4));
            Assert.That(call.Result.Log, Has.Some.Contains("old=00000000 new=07000000"));

            var refused = new EvalSession(Host(), mem)
            {
                TakeWriteResult = () => "eval write refused: 4 bytes at 0x00401000 are not mapped (nothing written)",
            };
            var r = refused.Begin("ffxu.dev.write_u32(0x401000, 7)\nreturn 'unreached'", 200, 10000);
            refused.Step(r);
            Assert.That(r.Done, Is.False);
            refused.Step(r);
            Assert.That(r.Done, Is.True);
            Assert.That(r.Result.Ok, Is.False, "a refused write ends the call instead of letting the script go on");
            StringAssert.Contains("not mapped", r.Result.Error);
            Assert.That(r.Result.ValueJson, Is.EqualTo("null"));
        }

        [Test]
        public void AShortMemoryReadIsAnErrorNeverZeros()
        {
            // Whole or refused at every layer. The player's own read raises before it would come back short;
            // a read function that does not has its short answer refused here, where the lane's head answered
            // zeros for the bytes it did not get.
            var shortRead = new EvalSession(Host(), new EvalMemory((_, length) => new byte[Math.Min(length, 2)]));
            var r = shortRead.Run("return ffxu.dev.u32(0x400000) + ffxu.dev.u16(0x400000)", 200, 1000);
            Assert.That(r.Ok, Is.False, "four bytes were asked for and two came back");
            StringAssert.Contains("short (2 of 4 bytes)", r.Error);
            Assert.That(r.ValueJson, Is.EqualTo("null"));

            var whole = new EvalSession(Host(), new EvalMemory((_, length) => Enumerable.Range(0, length).Select(i => (byte)(i + 1)).ToArray()));
            var ok = whole.Run("return ffxu.dev.u32(0x400000) .. ':' .. string.byte(ffxu.dev.bytes(0x400000, 3), 3)", 200, 1000);
            Assert.That(ok.Ok, Is.True, ok.Error);
            Assert.That(ok.ValueJson, Is.EqualTo("\"67305985:3\""), "a read of exactly the bytes asked for is data");
        }

        [Test]
        public void GameWithoutTheAskRefusesEvalMemory()
        {
            var quiet = new FFXU.Interop.FfxGame(allowDevBattleWin: false, allowDevEval: false);
            Assert.That(quiet.AllowDevEval, Is.False);
            Assert.That(quiet.EvalRead(0x400000, new byte[4]), Is.EqualTo(0));
            Assert.That(quiet.EvalWrite(0x400000, new byte[] { 1 }), Is.False);
            Assert.That(quiet.EvalBase, Is.EqualTo(0u));
            Assert.That(quiet.EvalWriteResult(), Is.EqualTo(""));
            Assert.That(new FFXU.Interop.FfxGame(allowDevBattleWin: false, allowDevEval: true).AllowDevEval,
                Is.EqualTo(FFXU.Runtime.BuildFlavor.IsDev), "only a development build takes the ask");
            // win_battle is asked through FFXU.Runtime's gate (never from FFXU.Modding, which the
            // BattleUiTests guard checks in the IL): without --lua-eval it stops before the game.
            Assert.That(FFXU.Runtime.BattleWinShortcut.RequestBattleWinForEval(null), Is.False);
        }

        private static string Source(string path) =>
            File.ReadAllText(Path.Combine(UnityEngine.Application.dataPath, path));

        [DllImport("libc.so.6", EntryPoint = "symlink")]
        private static extern int MakeSymlink(string target, string linkpath);
        [DllImport("libc.so.6", EntryPoint = "readlink")]
        private static extern IntPtr ReadLink(string path, byte[] buffer, IntPtr size);
        private static bool SymlinkThere(string path) => ReadLink(path, new byte[1], (IntPtr)1).ToInt64() > 0;

        [Test]
        public void ARequestRunsOnceAndAPlantedLinkIsNeverRead()
        {
            if (!EvalChannelFiles.Available) Assert.Ignore("the hardened channel calls need libc (Linux)");
            string req = Path.Combine(_dir, "req.json");
            bool broken = false;
            var warnings = new List<string>();
            string Take(string path) => LuaEvalFiles.TakeRequest(path, ref broken, warnings.Add);

            Assert.That(Take(req), Is.Null, "no request there: nothing");
            File.WriteAllText(req, "{\"id\":\"a1\"}");
            Assert.That(Take(req), Is.EqualTo("{\"id\":\"a1\"}"));
            Assert.That(File.Exists(req), Is.False, "taken: it cannot run a second time");
            Assert.That(Take(req), Is.Null);
            Assert.That(broken, Is.False, "a taken request breaks nothing");
            Assert.That(warnings, Is.Empty);

            // A symlink is deleted unread, whatever it points at.
            string elsewhere = Path.Combine(_dir, "elsewhere.json");
            File.WriteAllText(elsewhere, "{\"id\":\"planted\"}");
            string link = Path.Combine(_dir, "link.json");
            Assert.That(MakeSymlink(elsewhere, link), Is.EqualTo(0), "symlink(2) failed");
            Assert.That(Take(link), Is.Null, "a symlink is never read");
            Assert.That(File.ReadAllText(elsewhere), Is.EqualTo("{\"id\":\"planted\"}"), "what it points at is untouched");
            Assert.That(SymlinkThere(link), Is.False, "the link itself is deleted");
            StringAssert.Contains("symlink", warnings[0]);

            // Over the cap: dropped unread (the cap is checked on the open file, never by reading it all in).
            warnings.Clear();
            File.WriteAllBytes(req, new byte[LuaEvalFiles.MaxRequestBytes + 1]);
            Assert.That(Take(req), Is.Null);
            Assert.That(File.Exists(req), Is.False, "dropped");
            StringAssert.Contains("4 MiB", warnings[0]);

            // A request that cannot be taken away stops the channel rather than running every frame.
            warnings.Clear();
            string locked = Path.Combine(_dir, "locked");
            Directory.CreateDirectory(locked);
            string stuck = Path.Combine(locked, "req.json");
            File.WriteAllText(stuck, "{}");
            EvalChannelFiles.Chmod(locked, 0x140); // 0500: nothing in it can be removed
            try
            {
                bool brokenHere = false;
                Assert.That(LuaEvalFiles.TakeRequest(stuck, ref brokenHere, warnings.Add), Is.EqualTo("{}"));
                Assert.That(File.Exists(stuck), Is.True, "still there: this is the fault being handled");
                Assert.That(brokenHere, Is.True, "so the caller takes no request at all after it");
                StringAssert.Contains("could not be removed", warnings[0]);
            }
            finally { EvalChannelFiles.Chmod(locked, 0x1C0); }
        }

        [Test]
        public void AStaleHalfWrittenFileGoesEvenWhenItIsADanglingLink()
        {
            if (!EvalChannelFiles.Available) Assert.Ignore("the hardened channel calls need libc (Linux)");
            string link = Path.Combine(_dir, "resp-probe.json.tmp");
            Assert.That(MakeSymlink(Path.Combine(_dir, "not-there"), link), Is.EqualTo(0), "symlink(2) failed");
            Assert.That(SymlinkThere(link), Is.True, "the link is there and points at nothing");
            Assert.That(File.Exists(Path.Combine(_dir, "not-there")), Is.False, "what it points at is not");
            // (The player's runtime happens to answer File.Exists(link) true for a dangling link; a runtime that
            // follows the link there answers false, and the removal must not depend on that answer.)
            LuaEvalFiles.TryDelete(link);
            Assert.That(SymlinkThere(link), Is.False, "the link itself goes: under a reply's temporary name it would turn that reply away for good");

            string whole = Path.Combine(_dir, "resp-probe.json");
            File.WriteAllText(whole, "{}");
            Assert.That(MakeSymlink(whole, link), Is.EqualTo(0), "symlink(2) failed");
            LuaEvalFiles.TryDelete(link);
            Assert.That(SymlinkThere(link), Is.False, "a link to a real file goes too");
            Assert.That(File.ReadAllText(whole), Is.EqualTo("{}"), "what it points at stays");
            LuaEvalFiles.TryDelete(whole);
            Assert.That(File.Exists(whole), Is.False, "a stale file");
            Assert.DoesNotThrow(() => LuaEvalFiles.TryDelete(whole), "nothing there is fine");
        }

        [Test]
        public void ReleaseBuildCompilesTheChannelOutAndTheServerNeverWaits()
        {
            string server = Source("FFXU/Runtime/Modding/LuaEvalServer.cs");
            int gate = server.IndexOf("#if FFXU_RELEASE && !UNITY_EDITOR", StringComparison.Ordinal);
            int otherwise = server.IndexOf("#else", gate, StringComparison.Ordinal);
            int end = server.IndexOf("#endif", otherwise, StringComparison.Ordinal);
            int add = server.IndexOf("AddComponent<LuaEvalServer>(", StringComparison.Ordinal);
            Assert.That(gate, Is.GreaterThanOrEqualTo(0));
            Assert.That(otherwise, Is.GreaterThan(gate));
            Assert.That(add, Is.InRange(otherwise, end), "the component is added only in the non-release branch");
            Assert.That(server.IndexOf("AddComponent<LuaEvalServer>(", add + 1, StringComparison.Ordinal), Is.EqualTo(-1), "and nowhere else");
            // Without --lua-eval nothing is installed at all: no component, so nothing runs or allocates per frame.
            Assert.That(server.IndexOf("if (!flag) return;", StringComparison.Ordinal), Is.InRange(otherwise, add), "the flag gate comes first");
            Assert.That(Regex.Matches(server, Regex.Escape("GameSettings.Flag(\"lua-eval\")")).Count, Is.EqualTo(2),
                "the flag is read where the component is installed (once a build branch), never per frame");
            string eval = Source("FFXU/Runtime/Modding/ModHost.Eval.cs");
            Assert.That(server + eval, Does.Not.Contain("RequestResults("), "the eval takes no answer from the request queue (lane B456's rule)");
            Assert.That(server, Does.Not.Contain("Thread.Sleep"), "a waiting script never holds a frame");
            Assert.That(server, Does.Not.Contain(".Step(1)"), "a wait never advances a paused game: ffxu.dev.step(n) does, on request");
            // One slice a frame: LateUpdate pumps the call once and gives the frame back while it is
            // unfinished (the lane's first wait looped, and slept, inside the frame).
            string flat = server.Replace("\r\n", "\n");
            StringAssert.Contains("Pump(now);\n                if (_active != null) return;", flat);
            Assert.That(Regex.Matches(flat, @"\bPump\(now\)").Count, Is.EqualTo(2), "from LateUpdate, and once for a request's first frame");
        }

        [Test]
        public void ErrorsCarryTheLuaPositionAndATraceback()
        {
            var session = NoMemory(Host());
            var boom = session.Run("error('probe-boom')", 200, 1000);
            Assert.That(boom.Ok, Is.False);
            StringAssert.Contains("eval:(1,", boom.Error);
            StringAssert.Contains("probe-boom", boom.Error);
            Assert.That(boom.ValueJson, Is.EqualTo("null"));
            var syntax = session.Run("return 1 +", 200, 1000);
            Assert.That(syntax.Ok, Is.False);
            StringAssert.Contains("eval", syntax.Error);
            string json = EvalJson.WrapError(boom.Error, boom.Traceback, boom.Log, boom.Frames, boom.Ms, boom.OverMs);
            StringAssert.StartsWith("{\"ok\":false,\"error\":", json);
            StringAssert.Contains("\"traceback\":", json);
            StringAssert.Contains("\"ms\":", json);
            StringAssert.Contains("\"over_ms\":0}", json, "lane B545: how far past its budget a slice ran (here: no slice was stopped)");

            // The traceback is the Lua call stack the error was raised on (as debug.traceback prints it),
            // not the message twice: one line a frame, innermost first, the chunk included. A frame's line is
            // where that frame is, then its name: the innermost frame at the error itself.
            StringAssert.Contains("stack traceback:", boom.Traceback);
            string[] boomFrames = Frames(boom.Traceback);
            Assert.That(boomFrames.Length, Is.EqualTo(2), boom.Traceback);
            StringAssert.IsMatch(@"^\teval:\(1,\d+(?:-\d+)?\): in function 'error'$", boomFrames[0], "error itself, where it was called");
            Assert.That(boomFrames[1], Is.EqualTo("\tin main chunk"), "a call as a statement leaves the chunk no position: named, not placed");

            // The interpreter keeps a position for a lower frame when the instruction after its call has a
            // source ref (a call in an assignment or a return): then the frame's line is the call's.
            var nested = session.Run(
                "local function inner() error('nested-boom') end\n" +
                "local function outer()\n" +
                "  local r = inner()\n" +
                "  return r\n" +
                "end\n" +
                "local ok = outer()\n" +
                "return ok", 2000, 5000);
            Assert.That(nested.Ok, Is.False);
            Assert.That(nested.Error, Does.StartWith("eval:(1,"), "the error says where it was raised");
            Assert.That(nested.Traceback, Does.StartWith(nested.Error), "the traceback starts with the error itself");
            string[] nestedFrames = Frames(nested.Traceback);
            Assert.That(nestedFrames.Length, Is.EqualTo(4), nested.Traceback);
            StringAssert.IsMatch(@"^\teval:\(1,\d+(?:-\d+)?\): in function 'error'$", nestedFrames[0]);
            Assert.That(nestedFrames[1], Is.EqualTo("\tin function 'inner (local)'"),
                "inner called error as a statement: no position is kept for it, and none is made up");
            StringAssert.IsMatch(@"^\teval:\(3,\d+(?:-\d+)?\): in function 'outer \(local\)'$", nestedFrames[2], "the line that called inner");
            StringAssert.IsMatch(@"^\teval:\(6,\d+(?:-\d+)?\): in main chunk$", nestedFrames[3], "the line that called outer");

            // A host function that raises is a frame like any other, under its Lua name.
            var refused = session.Run("ffxu.on('update', function() end)", 200, 1000);
            Assert.That(refused.Ok, Is.False);
            string[] refusedFrames = Frames(refused.Traceback);
            Assert.That(refusedFrames.Length, Is.EqualTo(2), refused.Traceback);
            StringAssert.IsMatch(@"^\teval:\(1,\d+(?:-\d+)?\): in function 'ffxu\.on'$", refusedFrames[0], refused.Traceback);

            // Bounded like a reply's strings: a long message of the script's own and a deep stack stay small.
            var longError = session.Run("error(string.rep('x', 20000))", 2000, 5000);
            Assert.That(longError.Ok, Is.False);
            Assert.That(longError.Error.Length, Is.LessThanOrEqualTo(EvalSession.MaxErrorChars + 32));
            StringAssert.EndsWith("...(truncated)", longError.Error);
            var deep = session.Run("local function f(n) if n == 0 then error('deep-boom') end return f(n - 1) end\nreturn f(200)", 2000, 5000);
            Assert.That(deep.Ok, Is.False);
            Assert.That(deep.Traceback.Length, Is.LessThanOrEqualTo(EvalSession.MaxTraceChars + 32));
            Assert.That(Frames(deep.Traceback).Length, Is.EqualTo(EvalSession.MaxTraceFrames), "exactly the cap's frames");
            StringAssert.Contains("more)", deep.Traceback, "the frames past the cap are counted, not listed");
        }

        [Test]
        public void BudgetAppliesToEverySlice()
        {
            var r = NoMemory(Host()).Run("ffxu.dev.wait(1)\nwhile true do end", 50, 5000);
            Assert.That(r.Ok, Is.False);
            StringAssert.Contains("budget", r.Error);
            Assert.That(r.Frames, Is.EqualTo(2), "the second slice ran the loop and was stopped");
        }

        [Test]
        public void LuaYieldsOfAnyShapeAreWaited()
        {
            var session = NoMemory(Host());
            var counted = session.Run("coroutine.yield({frames = 2})\nreturn 'lua-yield'", 200, 5000);
            Assert.That(counted.Ok, Is.True, counted.Error);
            Assert.That(counted.ValueJson, Is.EqualTo("\"lua-yield\""));
            Assert.That(counted.Frames, Is.EqualTo(3), "a Lua yield names its wait too");
            var bare = session.Run("coroutine.yield('odd')\nreturn 'bare'", 200, 5000);
            Assert.That(bare.Ok, Is.True, bare.Error);
            Assert.That(bare.Frames, Is.EqualTo(2), "a yield that names no wait costs one frame");
        }

        [Test]
        public void AWaitingCallIsEndedByTheHostOrTheFrameCap()
        {
            var session = NoMemory(Host());
            var call = session.Begin("ffxu.dev.wait(1000)", 200, 10000);
            session.Step(call);
            Assert.That(call.Done, Is.False);
            session.Abort(call, "eval: the session was stopped while this call was waiting");
            Assert.That(call.Done, Is.True);
            Assert.That(call.Result.Ok, Is.False);
            StringAssert.Contains("session was stopped", call.Result.Error);

            var capped = session.Begin("ffxu.dev.wait(1000)", 200, 10000, frames: 4);
            while (!capped.Done) session.Step(capped);
            Assert.That(capped.Result.Ok, Is.False);
            StringAssert.Contains("too many frames", capped.Result.Error);
            Assert.That(capped.Frames, Is.EqualTo(5), "four slices ran, the fifth was refused");
        }

        [Test]
        public void SessionKeepsOnePlainTableAcrossCalls()
        {
            var session = new EvalSession(Host(), new EvalMemory((_, __) => { throw new Exception("no memory here"); }));
            var a = session.Run("session.n = (session.n or 0) + 1\nreturn session.n", 200, 1, sessionName: "probe");
            var b = session.Run("session.n = (session.n or 0) + 1\nreturn session.n", 200, 1, sessionName: "probe");
            Assert.That(a.Ok && b.Ok, Is.True, a.Error + b.Error);
            StringAssert.Contains("1", a.ValueJson);
            StringAssert.Contains("2", b.ValueJson);
        }

        [Test]
        public void TheLogAndASessionCopyAreBoundedLikeTheReply()
        {
            // Both are made after the chunk's last slice, outside its budget: neither may be endless.
            var session = NoMemory(Host());
            var many = session.Run("for i = 1, 5000 do print(i) end\nreturn 'done'", 2000, 5000);
            Assert.That(many.Ok, Is.True, many.Error);
            Assert.That(many.Log.Count, Is.EqualTo(EvalSession.MaxLogLines + 1), "the lines kept, then the count of the rest");
            StringAssert.Contains("were dropped", many.Log[EvalSession.MaxLogLines]);
            var huge = session.Run("local s = ''\nfor i = 1, 2000 do s = s .. '0123456789' end\nprint(s)\nreturn 'done'", 2000, 5000);
            Assert.That(huge.Ok, Is.True, huge.Error);
            StringAssert.EndsWith("...(truncated)", huge.Log[0]);
            Assert.That(huge.Log[0].Length, Is.LessThan(EvalJson.MaxString + 32));

            var script = new Script();
            Table Tree(int depth)
            {
                var t = new Table(script);
                for (int i = 1; i <= 10; i++)
                    t.Set("k" + i, depth <= 1 ? DynValue.NewNumber(i) : DynValue.NewTable(Tree(depth - 1)));
                return t;
            }
            int Count(object o)
            {
                if (o is Dictionary<string, object> map) { int n = 1; foreach (object v in map.Values) n += Count(v); return n; }
                if (o is List<object> list) { int n = 1; foreach (object v in list) n += Count(v); return n; }
                return 1;
            }
            // Each value of a copy weighs at least its entry's slot (24 bytes: EvalJson's count), so the walker's two a
            // value stay under twice the cap's worth of slots.
            Assert.That(Count(EvalJson.ToObject(DynValue.NewTable(Tree(5)))), Is.LessThanOrEqualTo(EvalJson.MaxSessionBytes / 12 + 1));
            Assert.That(EvalJson.ToJson(DynValue.NewTable(Tree(5)), script), Does.Contain("<truncated>"));
        }

        [Test]
        public void ANamedSessionStaysSmallDataInStringsValuesAndCount()
        {
            // A named session is kept for later calls for as long as the player runs: bounded in every part.
            var session = NoMemory(Host());
            var stored = session.Run("session.s = string.rep('x', 20000)\nreturn 'stored'", 2000, 5000, sessionName: "wide");
            Assert.That(stored.Ok, Is.True, stored.Error);
            var back = session.Run("return #session.s", 2000, 5000, sessionName: "wide");
            Assert.That(back.Ok, Is.True, back.Error);
            Assert.That(back.ValueJson, Is.EqualTo((EvalJson.MaxString + "...(truncated)".Length).ToString()),
                "a long string comes back cut like a reply's string");

            // A wide tree (200 tables of 200 entries) built inside the budget: its copy is not walked whole.
            var built = session.Run(
                "local t = {}\nfor i = 1, 200 do\nlocal c = {}\nfor j = 1, 200 do c['k' .. j] = j end\nt['k' .. i] = c\nend\n" +
                "session.t = t\nreturn 'built'", 2000, 5000, sessionName: "tree");
            Assert.That(built.Ok, Is.True, built.Error);
            var counted = session.Run(
                "local n = 0\nlocal function walk(v)\nn = n + 1\nif type(v) == 'table' then\nfor _, x in pairs(v) do n = n + 1\nwalk(x)\nend\nend\nend\n" +
                "walk(session)\nreturn n", 2000, 5000, sessionName: "tree");
            Assert.That(counted.Ok, Is.True, counted.Error);
            Assert.That(int.Parse(counted.ValueJson), Is.LessThanOrEqualTo(EvalJson.MaxSessionBytes / 12 + 1), "tables and values of the copy, all told");
            Assert.That(built.Log, Has.Some.Contains("cut"), "the reply said its session copy was cut at the byte cap");

            // Few by name: one more than the cap is refused, a name already in use still works.
            var many = NoMemory(Host());
            for (int i = 0; i < EvalSession.MaxSessions; i++)
            {
                var made = many.Run("return 'made'", 2000, 5000, sessionName: "s" + i);
                Assert.That(made.Ok, Is.True, made.Error);
            }
            var extra = many.Run("return 'extra'", 2000, 5000, sessionName: "one-too-many");
            Assert.That(extra.Ok, Is.False, "a named session past the cap");
            StringAssert.Contains("too many named sessions", extra.Error);
            var again = many.Run("return 'again'", 2000, 5000, sessionName: "s0");
            Assert.That(again.Ok, Is.True, again.Error);
        }

        // ---- lane B545: the budget's stop, the instruction limit, the session copy's byte cap -------------------------------

        [Test]
        public void TheBudgetStopsWithinFiveMsOfItsLimit()
        {
            // Whatever the script does (plain Lua, allocation, a host call each turn), the budget check must stop it
            // within 5 ms of its limit (EvalResult.OverMs, the reply's over_ms). Best of three a script and a
            // budget: a loaded box can hold any one run's clock. A host call gets no host credit in eval.
            // Release 274 (2026-12-21): on x-left the loops that grow a table stopped 20-61 ms over, at load 0.5 and at
            // load 25 per 16 cores alike, with the thread on its CPU and no collection: one growth step (a rehash of a
            // table millions long) is a single Lua step the clock check cannot split, so how far it runs over follows
            // the table's size and the box's speed (BACKLOG B545 (e)). Those loops are held to "does not hang" (200 ms,
            // RULES: speed is measured against the machine); the others keep 5 ms, judged only on a box under 0.75
            // runnable per core.
            // Release 274 run 9 (x-left, load 0.6 per core): the host-call loops (a dump, a state read) stopped 6.4 and
            // 8.9 ms over: each call allocates, and one collection of the editor's heap (a full one took 638 ms there)
            // is a pause no budget check can split. So each run starts on a freshly collected heap, and a run that met
            // a collection anyway is not judged; the best of the runs without one keeps the 5 ms bound (RULES B557).
            // Release 274 run 10: the dump loop still stopped 9.2 and 11.4 ms over at 20 ms (0 at 50 ms), with no
            // collection: a call is excused until it has done ModBudget.FreeSteps of work (lane B91), a host call counts
            // HostCallSteps, and about 1,250 dumps took longer than 20 ms on x-left, so the stop came at FreeSteps, not
            // at the deadline. That is the excuse working as meant; the host-call loops now spend FreeSteps first in
            // plain Lua (well under a millisecond), so the 5 ms bound measures the stop itself.
            // The further runs are only for a run that was held up: a script and a budget are done at the first run
            // inside their bound. A full collection of the editor's heap is most of this test's time (30 took 15 s), so
            // the first run takes the heap as it is and the three after it, if it comes to them, a collected one.
            double perCore = LoadPerCore();
            bool quiet = perCore <= 0.75;
            TestContext.WriteLine("load " + perCore.ToString("0.00") + " per core");
            var session = new EvalSession(Host(), new EvalMemory((_, __) => new byte[64]));
            string[] loops =
            {
                "while true do end",
                "local t = {}\nwhile true do t[#t + 1] = 1 end",
                "local t = {}\nwhile true do t[#t + 1] = {} end",
                PastFreeSteps + "while true do ffxu.dev.dump(0x1000, 64) end",
                PastFreeSteps + "while true do local _ = ffxu.state.map end",
            };
            foreach (string loop in loops)
            foreach (int budget in new[] { 20, 50 })
            {
                bool grows = loop.Contains("t[#t + 1]");
                double best = double.MaxValue, bestClean = double.MaxValue;
                for (int run = 0; run < 4; run++)
                {
                    if (run > 0)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }
                    int collections = GC.CollectionCount(0);
                    var r = session.Run(loop, budget, 5000);
                    bool clean = GC.CollectionCount(0) == collections;
                    Assert.That(r.Ok, Is.False, "the loop is stopped\n" + loop);
                    StringAssert.Contains("ran longer than its", r.Error, "stopped for its time, not for its limit\n" + loop);
                    Assert.That(r.Frames, Is.EqualTo(1), "stopped in the first slice");
                    Assert.That(r.SliceMs, Is.GreaterThanOrEqualTo(budget), "the slice ran its budget's time\n" + loop);
                    Assert.That(r.Ms, Is.GreaterThanOrEqualTo(r.SliceMs), "the call's time holds the slices'");
                    Assert.That(r.OverMs, Is.GreaterThanOrEqualTo(0));
                    if (r.OverMs < best) best = r.OverMs;
                    if (clean && r.OverMs < bestClean) bestClean = r.OverMs;
                    if (grows ? best <= 200 : !quiet || bestClean <= 5) break;
                }
                if (grows)
                    Assert.That(best, Is.LessThanOrEqualTo(200), "a growing table's stop does not hang\n" + loop + " @" + budget + " ms");
                else if (quiet && bestClean < double.MaxValue)
                    Assert.That(bestClean, Is.LessThanOrEqualTo(5), "the stop came within 5 ms of the limit (runs without a"
                        + " collection)\n" + loop + " @" + budget + " ms");
                else
                    TestContext.WriteLine("not judged (load " + perCore.ToString("0.00") + " per core, "
                                          + (quiet ? "every run met a collection" : "busy box") + "): "
                                          + best.ToString("0.0") + " ms over\n" + loop + " @" + budget + " ms");
            }
        }

        /// <summary>Plain Lua that does more than <see cref="ModBudget.FreeSteps"/> of work (about 2 instructions a turn)
        /// before a loop starts, so the loop's stop is judged against the deadline and not against the B91 excuse.</summary>
        private static readonly string PastFreeSteps = "for _ = 1, " + ModBudget.FreeSteps + " do end\n";

        /// <summary>The one-minute load average per logical core (Linux /proc/loadavg), or 0 where it cannot be read.</summary>
        private static double LoadPerCore()
        {
            try
            {
                string first = File.ReadAllText("/proc/loadavg").Split(' ')[0];
                return double.TryParse(first, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double load)
                    ? load / Math.Max(1, Environment.ProcessorCount) : 0;
            }
            catch (Exception) { return 0; }
        }

        [Test]
        public void AnInstructionLimitStopSaysWhichLimitStoppedIt()
        {
            // Lane B545: an eval budget could run out of its instruction limit first (a tight loop reaches a mod's
            // limit in about half a second) and then said it had run out of time. The stop names its limit now.
            var budget = new ModBudget();
            var script = new Script();
            script.AttachDebugger(budget);
            budget.Begin(60_000, 2_000);
            var byLimit = Assert.Throws<ScriptRuntimeException>(() => script.DoString("while true do end"));
            Assert.That(byLimit, Is.Not.Null);
            StringAssert.Contains("2,000-instruction limit", byLimit.Message);
            StringAssert.Contains("60000 ms budget", byLimit.Message);
            Assert.That(budget.Tripped && budget.TrippedByLimit, Is.True);
            Assert.That(budget.OverrunMs, Is.EqualTo(0), "no time was over: the limit stopped it");
            Assert.That(budget.Stop().Message, Is.EqualTo(byLimit.Message), "the same stop again");

            budget.Begin(0, ModHost.EvalMostInstructions);
            Assert.That(budget.Tripped || budget.TrippedByLimit, Is.False, "a new call starts clean");
            var byTime = Assert.Throws<ScriptRuntimeException>(() => script.DoString("local n = 0\nwhile true do n = n + 1 end"));
            Assert.That(byTime, Is.Not.Null);
            StringAssert.Contains("ran longer than its 0 ms budget", byTime.Message);
            Assert.That(budget.Tripped, Is.True);
            Assert.That(budget.TrippedByLimit, Is.False);
            Assert.That(budget.OverrunMs, Is.GreaterThan(0), "the lateness is measured");
            budget.End();

            // Eval's limit is a mod's, higher: its budgets run to 2000 ms (ModHost.EvalMaxBudgetMs).
            Assert.That(ModHost.EvalMostInstructions, Is.GreaterThan(ModBudget.MostInstructions));
        }

        [Test]
        public void SessionArraysAreCopiedWholeUpToTheByteCap()
        {
            // Lane B545: a named session's copy used to stop an array or a map at 64 entries whatever its size. Now
            // it is copied whole as far as the byte cap holds (EvalJson.MaxSessionBytes), and the copy says where it cut.
            var session = NoMemory(Host());
            EvalResult Store(int n) => session.Run(
                "session.a = {}\nfor i = 1, " + n + " do session.a[i] = i end\nreturn 'filled'", 2000, 5000, sessionName: "arrays");
            string Shape() => session.Run("return #session.a .. ' ' .. tostring(session.a[#session.a])", 2000, 5000, sessionName: "arrays").ValueJson;

            var small = Store(100);
            Assert.That(small.Ok, Is.True, small.Error);
            Assert.That(small.Log, Has.None.Contains("cut"), "100 numbers weigh little: the copy is whole");
            Assert.That(Shape(), Is.EqualTo("\"100 100\""), "an array of 100 comes back whole (it used to stop at 64)");

            Store(2000);
            Assert.That(Shape(), Is.EqualTo("\"2000 2000\""), "2000 numbers (24 bytes and 32 a number) still whole");

            var cut = Store(3000);
            Assert.That(cut.Ok, Is.True, cut.Error);
            Assert.That(Shape(), Is.EqualTo("\"2046 " + EvalJson.CutMarker + "\""),
                "the session's 50 bytes (its table, the slot of 'a' and its key) and the array's 24, then 2045 numbers at 32");
            Assert.That(cut.Log, Has.Exactly(1).EqualTo(EvalSession.SessionCutLine), "the reply's log says the copy was cut, once");

            var map = session.Run("session.m = {}\nfor i = 1, 100 do session.m['k' .. i] = i end\nreturn 'mapped'", 2000, 5000, sessionName: "maps");
            Assert.That(map.Ok, Is.True, map.Error);
            Assert.That(session.Run("local n = 0\nfor _ in pairs(session.m) do n = n + 1 end\nreturn n", 2000, 5000, sessionName: "maps").ValueJson,
                Is.EqualTo("100"), "a map of 100 comes back whole (it used to stop at 64)");

            // The copy itself: the cap counts a table 24 and an entry 24 for its slot and 8 for its number.
            var script = new Script();
            var wide = new Table(script);
            for (int i = 1; i <= 3000; i++) wide.Set(i, DynValue.NewNumber(i));
            var copy = (List<object>)EvalJson.ToObject(DynValue.NewTable(wide), out bool wasCut);
            Assert.That(wasCut, Is.True);
            Assert.That(copy.Count, Is.EqualTo(2048), "24 + 2047 x 32 = 65528 bytes, then the cap refuses the next slot");
            Assert.That(copy[2046], Is.EqualTo(2047.0));
            Assert.That(copy[2047], Is.EqualTo(EvalJson.CutMarker));
            Assert.That(EvalJson.ToObject(DynValue.NewTable(wide), out _), Is.InstanceOf<List<object>>(), "the one-argument copy still works");
            Assert.That(EvalJson.ToObject(DynValue.NewNumber(1), out bool scalarCut), Is.EqualTo(1.0));
            Assert.That(scalarCut, Is.False);
        }
    }

    /// <summary>Minimal IModServices stub: records log lines, refuses nothing.</summary>
    internal sealed class EvalServices : IModServices
    {
        public readonly List<string> Errors = new List<string>();
        /// <summary>Every log line of a real mod on the host, "mod id: text".</summary>
        public readonly List<string> Lines = new List<string>();
        /// <summary>Every pause request in order ("on" / "off").</summary>
        public readonly List<string> Pauses = new List<string>();
        public void Log(string modId, string text, bool error) { Lines.Add(modId + ": " + text); if (error) Errors.Add(modId + ": " + text); }
        public void Toast(string modId, string text, bool error) { }
        public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
        public string RequestSpeed(double speed) => null;
        public string RequestPause(object owner, bool on) { Pauses.Add(on ? "on" : "off"); return null; }
        public string RequestQuickSave() => "no saving here";
        public string BindKey(string modId, string modName, string name, string key, string label) => "eval: no key binds";
        public void ReleaseKeys(string modId) { }
        public string ReadMonsterJson(int id) => null;
        public string RegisterFileOverride(string modId, string archivePath, string hostPath) => "eval: no file overrides";
        public bool ClearFileOverride(string modId, string archivePath) => false;
        public void ClearFileOverrides(string modId) { }
        public string ReadKernelJson(string table, int id, out string error) { error = "eval: no kernel reads"; return null; }
        public string ReadMessage(string document, string key, out string error) { error = "eval: no message reads"; return null; }
        public ModFireState ReadFireState() => default;
        public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
        public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => null;
        public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => "eval: no fire tuning";
        public void ClearFireTuning(string modId) { }
        public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "eval: no clip overrides"; return 0; }
        public bool ClearClipOverride(string modId, int id) => false;
        public void ClearClipOverrides(string modId) { }
        public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error) { bones = sockets = null; kind = ""; error = "eval: no rigs"; return false; }
        bool IModServices.ReadSocket(int slot, string name, out ModSocket frame, out string error) { frame = default; error = "eval: no sockets"; return false; }
}
}
