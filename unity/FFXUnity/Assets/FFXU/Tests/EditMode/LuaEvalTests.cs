// FFXU (lane B530, lua-eval): the throwaway eval environment's JSON encoding, release gate,
// budget kill, multi-frame scripts and the memory-write boundary rule, without the game.
using System;
using System.Collections.Generic;
using System.IO;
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
        }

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
    }

    /// <summary>Minimal IModServices stub: records log lines, refuses nothing.</summary>
    internal sealed class EvalServices : IModServices
    {
        public readonly List<string> Errors = new List<string>();
        public void Log(string modId, string text, bool error) { if (error) Errors.Add(modId + ": " + text); }
        public void Toast(string modId, string text, bool error) { }
        public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
        public string RequestSpeed(double speed) => null;
        public string RequestPause(object owner, bool on) => null;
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
