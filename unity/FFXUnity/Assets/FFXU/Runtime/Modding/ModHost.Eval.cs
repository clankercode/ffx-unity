// FFXU (lane B530, lua-eval): one throwaway eval call. The environment is a real mod sandbox
// built by Sandbox() at the current API (ModManifest.CurrentApi, unchanged), on a Mod that is
// never added to _mods: no folder, no reload, no events fire into it, no Mods page row. The
// chunk runs as a MoonSharp coroutine so ffxu.dev.wait/wait_until can yield to later frames.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>Budgets for eval: a slice may hold a frame this long; a multi-frame call waits at most this long.</summary>
        public const double EvalDefaultBudgetMs = 200, EvalMaxBudgetMs = 2000;
        public const double EvalDefaultTimeoutMs = 10000, EvalMaxTimeoutMs = 120000;

        internal const string EvalModId = "lua-eval";

        /// <summary>The wait instruction a script yields to the host with (ffxu.dev.wait / wait_until).</summary>
        internal sealed class EvalWait
        {
            public int Frames;          // 0: until the condition holds
            public DynValue Condition;  // a Lua function, or nil for a counted wait
        }

        /// <summary>
        /// Builds the eval Mod and its Script, runs <paramref name="chunk"/> as a coroutine.
        /// <paramref name="stepFrame"/> is called once per extra frame the script waits for
        /// (the tests pass a probe; the live server pushes fresh state). Returns the last
        /// resume's value, or null when the call is still waiting (then <paramref name="wait"/>
        /// says why). Throws ScriptRuntimeException on a Lua error; the budget sets
        /// <paramref name="budgetTripped"/>.
        /// </summary>
        internal DynValue EvalResume(Mod m, DynValue co, double budgetMs, ref bool budgetTripped, ref EvalWait wait)
        {
            budgetTripped = false;
            m.Budget.Begin(budgetMs);
            try
            {
                var ret = co.Coroutine.Resume();
                if (m.Budget.Tripped)
                {
                    budgetTripped = true;
                    throw new ScriptRuntimeException("eval: over its " + budgetMs.ToString("0.#") + " ms budget");
                }
                // A yield comes back as a tuple of the yielded values, or (from a CLR
                // callback) as the YieldRequest itself; only the coroutine's state
                // tells a yield from a return. Handle both shapes.
                if (co.Coroutine.State == CoroutineState.Suspended
                    || co.Coroutine.State == CoroutineState.ForceSuspended
                    || ret.Type == DataType.YieldRequest)
                {
                    // A single yielded value comes back bare (not tuple-wrapped).
                    wait = ReadWait(ret.Type == DataType.Tuple ? ret.Tuple
                        : ret.Type == DataType.YieldRequest ? ret.YieldRequest.ReturnValues
                        : new[] { ret });
                    return null;
                }
                wait = null;
                return ret;
            }
            finally { m.Budget.End(); }
        }

        /// <summary>Reads a yielded <c>{frames=N}</c> / <c>{until=fn}</c> table (bad shapes wait one frame).</summary>
        private static EvalWait ReadWait(DynValue[] values)
        {
            if (values != null && values.Length > 0 && values[0].Type == DataType.Table)
            {
                var t = values[0].Table;
                var until = t.Get("until");
                if (until.Type == DataType.Function || until.Type == DataType.ClrFunction)
                    return new EvalWait { Frames = 0, Condition = until };
                var frames = t.Get("frames");
                if (frames.Type == DataType.Number)
                    return new EvalWait { Frames = Math.Max(1, (int)frames.Number) };
            }
            return new EvalWait { Frames = 1 };
        }

        /// <summary>Asks a wait_until condition (under the same slice budget). Errors count as not yet met.</summary>
        internal bool EvalCondition(Mod m, DynValue fn, double budgetMs)
        {
            m.Budget.Begin(budgetMs);
            try
            {
                var r = m.Script.Call(fn);
                if (m.Budget.Tripped) return false;
                if (r.Type == DataType.Boolean) return r.Boolean;
                return r.Type != DataType.Nil;
            }
            catch (InterpreterException) { return false; }
            finally { m.Budget.End(); }
        }

        /// <summary>
        /// Makes the throwaway eval Mod: the full current-API sandbox, minus the store, the
        /// panel and the toast (eval has neither), plus the <c>ffxu.dev</c> table wired by
        /// <paramref name="dev"/> (memory, shortcuts; the wait helpers are Lua below).
        /// </summary>
        internal Mod MakeEvalMod(Action<Mod, Table> dev, List<string> captureLog)
        {
            var m = new Mod
            {
                Id = EvalModId,
                Name = "lua-eval",
                Version = "",
                Folder = "",
                Manifest = new ModManifest
                {
                    Id = EvalModId, Name = "lua-eval", Version = "", Api = ModManifest.CurrentApi, Enabled = true,
                },
                Enabled = true,
                Running = true,
                Settings = new Dictionary<string, object>(StringComparer.Ordinal),
            };
            Sandbox(m, new Dictionary<string, object>(StringComparer.Ordinal));

            // print and ffxu.log belong to the reply, not the Mods log: replace Sandbox's
            // ModLog callbacks (they share ModHost.Join for the same formatting/round-trip).
            m.Script.Globals.Set("print", DynValue.NewCallback((c, a) =>
            {
                if (captureLog != null) captureLog.Add(Join(a));
                return DynValue.Nil;
            }, "print"));

            var ffxu = EvalUnwrap(m, m.Script.Globals.Get("ffxu").Table);
            ffxu.Set("log", DynValue.NewCallback((c, a) =>
            {
                if (captureLog != null) captureLog.Add(Join(a));
                return DynValue.Nil;
            }, "log"));
            // No store, no panel, no toast in eval (the brief): the calls become log lines.
            ffxu.Remove("store");
            var ui = EvalUnwrap(m, ffxu.Get("ui")?.Table);
            if (ui != null)
            {
                ui.Set("toast", DynValue.NewCallback((c, a) =>
                {
                    captureLog?.Add("[toast] " + (a[0].Type == DataType.String ? a[0].String : ""));
                    return DynValue.Nil;
                }, "toast"));
                ui.Set("panel", DynValue.NewCallback((c, a) => DynValue.Nil, "panel"));
                ui.Set("hide_panel", DynValue.NewCallback((c, a) => DynValue.Nil, "hide_panel"));
            }

            var devs = new Table(m.Script);
            devs.Set("wait", DynValue.NewCallback((c, a) =>
            {
                int n = a[0].Type == DataType.Number ? Math.Max(1, (int)a[0].Number) : 1;
                var t = new Table(m.Script);
                t.Set("frames", DynValue.NewNumber(n));
                return DynValue.NewYieldReq(new[] { DynValue.NewTable(t) });
            }, "wait"));
            devs.Set("wait_until", DynValue.NewCallback((c, a) =>
            {
                if (a[0].Type != DataType.Function && a[0].Type != DataType.ClrFunction)
                    throw new ScriptRuntimeException("ffxu.dev.wait_until: the condition must be a function");
                var t = new Table(m.Script);
                t.Set("until", a[0]);
                return DynValue.NewYieldReq(new[] { DynValue.NewTable(t) });
            }, "wait_until"));
            dev?.Invoke(m, devs);
            ffxu.Set("dev", ReadOnly(m, devs, "ffxu.dev"));
            return m;
        }

        /// <summary>The table behind a read-only wrapper (or the table itself).</summary>
        internal static Table EvalUnwrap(Mod m, Table t) => EvalJson.Unwrap(t);

        /// <summary>Pushes the host state into an eval Mod (the same code mods read).</summary>
        internal void PushEvalState(Mod m)
        {
            m.Running = true;
            PushState(m);
        }

        /// <summary>Stops an eval Mod without a trace: no keep-store, no toast, nothing.</summary>
        internal void DropEvalMod(Mod m)
        {
            if (m == null) return;
            m.Running = false;
            m.Script = null;
            m.State = m.Room = null;
        }
    }

    /// <summary>
    /// Runs eval chunks on a ModHost: a fresh Script (and fresh environment) per call, the
    /// ModBudget per slice, and coroutine yields for multi-frame waits. A named session keeps
    /// one plain table between calls, held here in memory only.
    /// </summary>
    public sealed class EvalSession
    {
        private readonly ModHost _host;
        private readonly EvalMemory _memory;
        private readonly Action<ModHost.Mod, Table> _dev;
        private readonly Dictionary<string, object> _sessions = new Dictionary<string, object>(StringComparer.Ordinal);
        /// <summary>The game's input/shortcut hooks for ffxu.dev (warp, battle-win, speed, pause, step, tap, shot).</summary>
        public EvalDevHooks Hooks;

        public EvalSession(ModHost host, EvalMemory memory, Action<ModHost.Mod, Table> dev = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _memory = memory ?? new EvalMemory((_, __) => { throw new InvalidOperationException("no memory"); });
            _dev = dev ?? DevTable;
        }

        /// <summary>The default ffxu.dev table: memory reads/writes (no shortcuts without hooks).</summary>
        private void DevTable(ModHost.Mod m, Table devs)
        {
            var mem = _memory;
            uint Addr(CallbackArguments a, int i)
            {
                if (a[i].Type != DataType.Number) throw new ScriptRuntimeException("ffxu.dev: an address must be a number");
                return unchecked((uint)a[i].Number);
            }
            devs.Set("u8", DynValue.NewCallback((c, a) => DynValue.NewNumber(mem.U8(Addr(a, 0))), "u8"));
            devs.Set("u16", DynValue.NewCallback((c, a) => DynValue.NewNumber(mem.U16(Addr(a, 0))), "u16"));
            devs.Set("u32", DynValue.NewCallback((c, a) => DynValue.NewNumber(mem.U32(Addr(a, 0))), "u32"));
            devs.Set("i32", DynValue.NewCallback((c, a) => DynValue.NewNumber(mem.I32(Addr(a, 0))), "i32"));
            devs.Set("f32", DynValue.NewCallback((c, a) => DynValue.NewNumber(mem.F32(Addr(a, 0))), "f32"));
            devs.Set("bytes", DynValue.NewCallback((c, a) =>
            {
                int n = a[1].Type == DataType.Number ? (int)a[1].Number : 0;
                return DynValue.NewString(EncodingLatin1(mem.ReadBytes(Addr(a, 0), n)));
            }, "bytes"));
            devs.Set("dump", DynValue.NewCallback((c, a) =>
            {
                int n = a[1].Type == DataType.Number ? (int)a[1].Number : 64;
                return DynValue.NewString(EvalMemory.Dump(Addr(a, 0), mem.ReadBytes(Addr(a, 0), Math.Min(n, 256))));
            }, "dump"));
            devs.Set("write_u8", DynValue.NewCallback((c, a) => { mem.WriteU8(Addr(a, 0), (byte)(a[1].CastToNumber() ?? 0)); LogWrite(m, "u8", Addr(a, 0)); return DynValue.True; }, "write_u8"));
            devs.Set("write_u16", DynValue.NewCallback((c, a) => { mem.WriteU16(Addr(a, 0), (ushort)(a[1].CastToNumber() ?? 0)); LogWrite(m, "u16", Addr(a, 0)); return DynValue.True; }, "write_u16"));
            devs.Set("write_u32", DynValue.NewCallback((c, a) => { mem.WriteU32(Addr(a, 0), unchecked((uint)(a[1].CastToNumber() ?? 0))); LogWrite(m, "u32", Addr(a, 0)); return DynValue.True; }, "write_u32"));
            devs.Set("write_i32", DynValue.NewCallback((c, a) => { mem.WriteI32(Addr(a, 0), (int)(a[1].CastToNumber() ?? 0)); LogWrite(m, "i32", Addr(a, 0)); return DynValue.True; }, "write_i32"));
            devs.Set("write_f32", DynValue.NewCallback((c, a) => { mem.WriteF32(Addr(a, 0), (float)(a[1].CastToNumber() ?? 0)); LogWrite(m, "f32", Addr(a, 0)); return DynValue.True; }, "write_f32"));
            devs.Set("write_bytes", DynValue.NewCallback((c, a) =>
            {
                if (a[1].Type != DataType.String) throw new ScriptRuntimeException("ffxu.dev.write_bytes: bytes must be a string");
                mem.WriteBytes(Addr(a, 0), EncodingLatin1Bytes(a[1].String));
                LogWrite(m, "bytes", Addr(a, 0));
                return DynValue.True;
            }, "write_bytes"));
            if (Hooks != null) Hooks.Wire(m, devs, this);
        }

        private void LogWrite(ModHost.Mod m, string kind, uint addr)
        {
            // The old value was read by the caller where it matters; the native write logs its
            // own line too. This is the eval-side record (in the reply's log).
            EvalLogLine?.Invoke($"ffxu.dev: write {kind} @0x{addr:x8}");
        }

        /// <summary>Set by the live server to collect write lines into the reply.</summary>
        internal Action<string> EvalLogLine;

        private static string EncodingLatin1(byte[] b)
        {
            var chars = new char[b.Length];
            for (int i = 0; i < b.Length; i++) chars[i] = (char)b[i];
            return new string(chars);
        }

        private static byte[] EncodingLatin1Bytes(string s)
        {
            var b = new byte[s.Length];
            for (int i = 0; i < s.Length; i++) b[i] = s[i] <= 255 ? (byte)s[i] : (byte)'?';
            return b;
        }

        internal string[] SessionKeys() => new List<string>(_sessions.Keys).ToArray();

        /// <summary>
        /// Runs one chunk to completion, stepping it once per frame while it waits.
        /// <paramref name="stepFrame"/> runs once per waited frame, before the condition
        /// check and the next resume (tests advance the host state with it; the live server
        /// steps the game one frame and pushes fresh state with it). Null: frames pass
        /// without the game moving (a counted wait still completes).
        /// </summary>
        public EvalResult Run(string code, double budgetMs, double timeoutMs, int frames = 0,
            Action stepFrame = null, string sessionName = null)
        {
            var result = new EvalResult();
            var sw = Stopwatch.StartNew();
            double budget = ClampBudget(budgetMs);
            double timeout = ClampTimeout(timeoutMs);
            var log = result.Log;
            EvalLogLine = line => log.Add(line);
            ModHost.Mod m = null;
            try
            {
                m = _host.MakeEvalMod(_dev, log);
                _host.PushEvalState(m);
                var script = m.Script;

                // Fresh environment: globals through __index, plus this call's session table.
                var env = new Table(script);
                var meta = new Table(script);
                meta.Set("__index", DynValue.NewTable(script.Globals));
                env.MetaTable = meta;
                object sessionData = null;
                Table sessionTable = null;
                if (!string.IsNullOrEmpty(sessionName))
                {
                    _sessions.TryGetValue(sessionName, out sessionData);
                    sessionTable = ToLuaTable(script, sessionData);
                    env.Set("session", DynValue.NewTable(sessionTable));
                }

                DynValue chunk;
                try { chunk = script.LoadString(code ?? "", env, "eval"); }
                catch (InterpreterException e)
                {
                    result.Ok = false; result.Error = Message(e); result.Traceback = Message(e);
                    return Finish(result, sw);
                }
                var co = script.CreateCoroutine(chunk);
                ModHost.EvalWait wait = null;
                bool tripped = false;
                DynValue ret = null;
                int frame = 0;
                int maxFrames = frames > 0 ? frames : 100000;
                while (true)
                {
                    _memory.AtBoundary = true;
                    try { ret = _host.EvalResume(m, co, budget, ref tripped, ref wait); }
                    finally { _memory.AtBoundary = false; }
                    result.Frames = frame + 1;
                    if (ret != null) break;
                    if (wait == null) break;
                    // Still waiting: step frames until the wait is done or the timeout passes.
                    // A condition wait carries Frames=0: step until the condition holds.
                    bool condWait = wait.Condition != null;
                    int need = condWait ? int.MaxValue : wait.Frames;
                    while (need > 0)
                    {
                        frame++;
                        stepFrame?.Invoke();
                        _host.PushEvalState(m);
                        if (sw.Elapsed.TotalMilliseconds > timeout)
                        {
                            result.Ok = false;
                            result.Error = "eval: timed out after " + timeout.ToString("0") + " ms";
                            result.Traceback = result.Error;
                            return Finish(result, sw);
                        }
                        if (frame > maxFrames)
                        {
                            result.Ok = false;
                            result.Error = "eval: too many frames";
                            result.Traceback = result.Error;
                            return Finish(result, sw);
                        }
                        if (wait.Condition != null)
                        {
                            if (_host.EvalCondition(m, wait.Condition, budget)) { need = 0; break; }
                        }
                        else need--;
                    }
                    result.Frames = frame + 1;
                }
                result.Ok = true;
                result.ValueJson = EvalJson.ToJson(ret == null ? DynValue.Nil : ret, script);
                if (sessionTable != null && !string.IsNullOrEmpty(sessionName))
                    _sessions[sessionName] = EvalJson.ToObject(DynValue.NewTable(sessionTable));
                return Finish(result, sw);
            }
            catch (InterpreterException e)
            {
                result.Ok = false;
                result.Error = Message(e);
                result.Traceback = e.DecoratedMessage ?? e.Message;
                return Finish(result, sw);
            }
            catch (Exception e)
            {
                result.Ok = false;
                result.Error = e.GetType().Name + ": " + e.Message;
                result.Traceback = result.Error;
                return Finish(result, sw);
            }
            finally
            {
                _memory.AtBoundary = false;
                EvalLogLine = null;
                if (m != null) _host.DropEvalMod(m);
            }
        }

        private static EvalResult Finish(EvalResult r, Stopwatch sw)
        {
            r.Ms = sw.Elapsed.TotalMilliseconds;
            return r;
        }

        private static string Message(InterpreterException e) =>
            string.IsNullOrEmpty(e.DecoratedMessage) ? e.Message : e.DecoratedMessage;

        internal static double ClampBudget(double ms) =>
            double.IsNaN(ms) || ms <= 0 ? ModHost.EvalDefaultBudgetMs : Math.Min(ms, ModHost.EvalMaxBudgetMs);

        internal static double ClampTimeout(double ms) =>
            double.IsNaN(ms) || ms <= 0 ? ModHost.EvalDefaultTimeoutMs : Math.Min(ms, ModHost.EvalMaxTimeoutMs);

        private static Table ToLuaTable(Script script, object data)
        {
            var t = new Table(script);
            if (data is Dictionary<string, object> map)
                foreach (var kv in map) t.Set(kv.Key, ToLua(script, kv.Value));
            else if (data is List<object> list)
                for (int i = 0; i < list.Count; i++) t.Set(i + 1, ToLua(script, list[i]));
            return t;
        }

        private static DynValue ToLua(Script script, object data)
        {
            switch (data)
            {
                case null: return DynValue.Nil;
                case bool b: return b ? DynValue.True : DynValue.False;
                case double d: return DynValue.NewNumber(d);
                case string s: return DynValue.NewString(s);
                case Dictionary<string, object> map: return DynValue.NewTable(ToLuaTable(script, map));
                case List<object> list: return DynValue.NewTable(ToLuaTable(script, list));
                default: return DynValue.Nil;
            }
        }
    }

    /// <summary>The live shortcuts behind ffxu.dev (warp, win, speed, pause, step, tap, shot). Null hooks: no shortcuts.</summary>
    public sealed class EvalDevHooks
    {
        public Func<int, int, string> Warp;        // map, entrance -> refusal or null
        public Func<string> WinBattle;             // -> refusal or null
        public Func<double, string> Speed;         // -> refusal or null
        public Func<bool, string> Pause;           // -> refusal or null
        public Func<uint, string> Step;            // updates -> refusal or null
        public Func<string, string> Tap;           // key name -> refusal or null
        public Func<string, string> Shot;          // name -> refusal or null (writes under the data folder)

        internal void Wire(ModHost.Mod m, Table devs, EvalSession session)
        {
            if (Warp != null) devs.Set("warp", DynValue.NewCallback((c, a) =>
                Answer(Warp((int)(a[0].CastToNumber() ?? 0), a[1].Type == DataType.Number ? (int)a[1].Number : 0)), "warp"));
            if (WinBattle != null) devs.Set("win_battle", DynValue.NewCallback((c, a) => Answer(WinBattle()), "win_battle"));
            if (Speed != null) devs.Set("speed", DynValue.NewCallback((c, a) => Answer(Speed(a[0].CastToNumber() ?? 1)), "speed"));
            if (Pause != null) devs.Set("pause", DynValue.NewCallback((c, a) => Answer(Pause(a[0].Type == DataType.Boolean && a[0].Boolean)), "pause"));
            if (Step != null) devs.Set("step", DynValue.NewCallback((c, a) => Answer(Step((uint)Math.Max(1, a[0].CastToNumber() ?? 1))), "step"));
            if (Tap != null) devs.Set("tap", DynValue.NewCallback((c, a) => Answer(Tap(a[0].Type == DataType.String ? a[0].String : "")), "tap"));
            if (Shot != null) devs.Set("shot", DynValue.NewCallback((c, a) => Answer(Shot(a[0].Type == DataType.String ? a[0].String : "eval.png")), "shot"));
        }

        private static DynValue Answer(string refusal) =>
            refusal == null ? DynValue.True : DynValue.NewTuple(new[] { DynValue.False, DynValue.NewString(refusal) });
    }
}
