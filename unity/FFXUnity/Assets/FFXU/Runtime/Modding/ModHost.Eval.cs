// FFXU (lane B530, lua-eval): one throwaway eval call. The environment is a real mod sandbox
// built by Sandbox() at the current API (ModManifest.CurrentApi, unchanged), on a Mod that is
// never added to _mods: no folder, no reload, no events fire into it, no Mods page row. The
// chunk runs as a MoonSharp coroutine so ffxu.dev.wait/wait_until (and a memory write) can
// yield to later frames. One call is stepped one slice a frame (EvalCall.Step): a wait never
// blocks the host's frame, and the game's own frame (input, room loads) goes on under it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>Budgets for eval: a slice may hold a frame this long; a multi-frame call lasts at most this long.</summary>
        public const double EvalDefaultBudgetMs = 200, EvalMaxBudgetMs = 2000;
        /// <summary>
        /// Lane B545: the instruction limit of an eval call, in case its clock does not move. A mod's
        /// (<see cref="ModBudget.MostInstructions"/>) is what a tight Lua loop runs in about 0.7 s, under an eval call's
        /// biggest budget (2000 ms), so without this a long eval budget was cut early by the limit, with the time's message.
        /// </summary>
        public const long EvalMostInstructions = 8 * ModBudget.MostInstructions;
        public const double EvalDefaultTimeoutMs = 10000, EvalMaxTimeoutMs = 120000;

        internal const string EvalModId = "lua-eval";

        /// <summary>The wait instruction a script yields to the host with (ffxu.dev.wait / wait_until, a memory write).</summary>
        internal sealed class EvalWait
        {
            public int Frames;          // 0: until the condition holds
            public DynValue Condition;  // a Lua function, or nil for a counted wait
            public bool Write;          // until the queued memory write's outcome arrives
        }

        /// <summary>The stop of a budget that tripped in a call that returned anyway: the budget's own, raised again.</summary>
        internal static ScriptRuntimeException BudgetStop(Mod m) => m.Budget.Stop();

        /// <summary>
        /// Resumes <paramref name="co"/> once under a fresh slice budget. Returns the last
        /// resume's value, or null when the call waits (then <paramref name="wait"/> says for
        /// what). Throws ScriptRuntimeException on a Lua error; the budget sets
        /// <paramref name="budgetTripped"/>.
        /// </summary>
        internal DynValue EvalResume(Mod m, DynValue co, double budgetMs, ref bool budgetTripped, ref EvalWait wait)
        {
            budgetTripped = false;
            m.Budget.Begin(budgetMs, EvalMostInstructions);
            try
            {
                var ret = co.Coroutine.Resume();
                if (m.Budget.Tripped)
                {
                    budgetTripped = true;
                    throw BudgetStop(m); // lane B545: the budget's own stop (its time or its limit), not a second message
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

        /// <summary>Reads a yielded <c>{frames=N}</c> / <c>{until=fn}</c> / <c>{write=true}</c> table (bad shapes wait one frame).</summary>
        private static EvalWait ReadWait(DynValue[] values)
        {
            if (values != null && values.Length > 0 && values[0].Type == DataType.Table)
            {
                var t = values[0].Table;
                var until = t.Get("until");
                if (until.Type == DataType.Function || until.Type == DataType.ClrFunction)
                    return new EvalWait { Frames = 0, Condition = until };
                if (t.Get("write").Type == DataType.Boolean && t.Get("write").Boolean)
                    return new EvalWait { Write = true };
                var frames = t.Get("frames");
                if (frames.Type == DataType.Number)
                    return new EvalWait { Frames = Math.Max(1, (int)frames.Number) };
            }
            return new EvalWait { Frames = 1 };
        }

        /// <summary>
        /// Asks a wait_until condition (under the same slice budget). Errors count as not yet
        /// met; the last one is kept in <paramref name="error"/> for the timeout's message.
        /// </summary>
        internal bool EvalCondition(Mod m, DynValue fn, double budgetMs, ref string error)
        {
            m.Budget.Begin(budgetMs, EvalMostInstructions);
            try
            {
                var r = m.Script.Call(fn);
                if (m.Budget.Tripped)
                {
                    error = m.Budget.TrippedByLimit ? "its last run went past the instruction limit" : "its last run went over the budget";
                    return false;
                }
                error = null;
                if (r.Type == DataType.Boolean) return r.Boolean;
                return r.Type != DataType.Nil;
            }
            catch (InterpreterException e) { error = Message(e); return false; }
            finally { m.Budget.End(); }
        }

        /// <summary>
        /// Makes the throwaway eval Mod: the full current-API sandbox, minus the store, the
        /// panel and the toast (eval has neither), plus the <c>ffxu.dev</c> table wired by
        /// <paramref name="dev"/> (memory, shortcuts; the wait helpers are Lua below). What the
        /// chunk prints goes to <paramref name="capture"/>: the call's reply log, which bounds it.
        /// </summary>
        internal Mod MakeEvalMod(Action<Mod, Table> dev, Action<string> capture)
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
            // Lane B545: no host credit in eval. A mod's call gets FFXU's own work inside it back (lane B396); a script
            // that loops on a host call here asks for that work itself, and used to run up to 50 ms past its budget.
            m.Budget.HostCreditLimitMs = 0;

            // print and ffxu.log belong to the reply, not the Mods log: replace Sandbox's
            // ModLog callbacks (they share ModHost.Join for the same formatting/round-trip).
            m.Script.Globals.Set("print", DynValue.NewCallback((c, a) =>
            {
                capture?.Invoke(Join(a));
                return DynValue.Nil;
            }, "print"));

            var ffxu = EvalUnwrap(m, m.Script.Globals.Get("ffxu").Table);
            ffxu.Set("log", DynValue.NewCallback((c, a) =>
            {
                capture?.Invoke(Join(a));
                return DynValue.Nil;
            }, "log"));
            // No store, no panel, no toast in eval (the brief): the calls become log lines.
            ffxu.Remove("store");
            var ui = EvalUnwrap(m, ffxu.Get("ui")?.Table);
            if (ui != null)
            {
                ui.Set("toast", DynValue.NewCallback((c, a) =>
                {
                    capture?.Invoke("[toast] " + (a[0].Type == DataType.String ? a[0].String : ""));
                    return DynValue.Nil;
                }, "toast"));
                ui.Set("panel", DynValue.NewCallback((c, a) => DynValue.Nil, "panel"));
                ui.Set("hide_panel", DynValue.NewCallback((c, a) => DynValue.Nil, "hide_panel"));
            }
            // No events and no tasks either (the review): a chunk ends with its reply, so a
            // handler would never fire. Say so instead of taking it.
            DynValue NoEvents(string what) => DynValue.NewCallback((c, a) =>
                throw new ScriptRuntimeException(what + ": eval scripts have no events (a chunk ends with its reply);" +
                    " wait with ffxu.dev.wait / ffxu.dev.wait_until"), what);
            ffxu.Set("on", NoEvents("ffxu.on"));
            ffxu.Set("off", NoEvents("ffxu.off"));
            ffxu.Set("task", NoEvents("ffxu.task"));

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

        /// <summary>
        /// Ends an eval Mod the way a stopped mod ends: everything its script asked the host
        /// for (a held pause, key binds, HUD claims, file overrides...) is released. No keep-store,
        /// no toast, no Mods log line: the Mod was never registered.
        /// </summary>
        internal void DropEvalMod(Mod m)
        {
            if (m == null) return;
            m.Store = null; // the eval has no store to keep (not on disk, not in _kept)
            Stop(m);
        }

    }

    /// <summary>
    /// One eval call in flight. <see cref="EvalSession.Begin"/> makes it; <see cref="Step"/> runs
    /// one slice: the first resumes the chunk, each later one lets one frame pass (a counted
    /// wait, a wait_until condition, a memory write's outcome) and resumes when the wait is over.
    /// </summary>
    public sealed class EvalCall
    {
        /// <summary>The request's id (the reply file's name).</summary>
        public string Id = "";
        /// <summary>The answer once <see cref="Done"/>; its log grows while the call runs.</summary>
        public readonly EvalResult Result = new EvalResult();
        /// <summary>True once the call ended, any way it ended.</summary>
        public bool Done { get; internal set; }
        /// <summary>Slices started so far: one a frame, so this is how many frames the call used.</summary>
        public int Frames { get; internal set; }
        /// <summary>What the script is waiting for between two slices.</summary>
        internal ModHost.EvalWait Wait;
        internal int WaitLeft;
        internal string LastConditionError;
        internal ModHost.Mod Mod;
        internal DynValue Co;
        internal Table SessionTable;
        internal string SessionName;
        internal double Budget, Timeout;
        internal int MaxFrames;
        internal Stopwatch Clock;
        /// <summary>Log lines past <see cref="EvalSession.MaxLogLines"/>: counted, not kept.</summary>
        internal int Dropped;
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

        /// <summary>
        /// Set by the live server: the outcome of the last queued memory write, or "" until the
        /// game thread reached its frame boundary. Null (the tests): writes complete inside the call.
        /// </summary>
        public Func<string> TakeWriteResult;

        /// <summary>Set while a call runs: a line for the reply's log.</summary>
        private Action<string> _log;

        /// <summary>Slices a frame may start without the call ending before the server drops it
        /// (a script in a tight wait loop without a timeout of its own).</summary>
        public const int MaxFrames = 100000;

        /// <summary>Lane B545: the log line that says a named session's copy was cut at <see cref="EvalJson.MaxSessionBytes"/>
        /// (a "<see cref="EvalJson.CutMarker"/>" value marks where).</summary>
        public const string SessionCutLine = "eval: the session's copy was cut at its byte cap (65536): a \"" + EvalJson.CutMarker +
            "\" value marks where it was cut";

        /// <summary>
        /// Log lines a reply holds. The log is written up after the chunk's last slice, outside
        /// its budget, so it is bounded whatever the chunk printed; the rest is counted.
        /// </summary>
        public const int MaxLogLines = 500;

        /// <summary>
        /// Named sessions held at once. They live in memory for as long as the player runs, so
        /// a new name past this is refused (a name already in use still works).
        /// </summary>
        public const int MaxSessions = 32;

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
            // A write goes to the game thread's frame boundary: while the game is paused, onto the
            // frame where it parks (no update runs for it, lane B545); otherwise the next update
            // runs it. With a native memory the call yields until the outcome is back (a later slice
            // logs it, or ends the call with the refusal); with a synchronous memory it is over
            // when the call returns.
            DynValue Write(string name, Action<ScriptExecutionContext, CallbackArguments> raw)
            {
                return DynValue.NewCallback((c, a) =>
                {
                    raw(c, a);
                    if (TakeWriteResult == null) return DynValue.True;
                    var t = new Table(m.Script);
                    t.Set("write", DynValue.True);
                    return DynValue.NewYieldReq(new[] { DynValue.NewTable(t) });
                }, name);
            }
            devs.Set("write_u8", Write("write_u8", (c, a) => mem.WriteU8(Addr(a, 0), (byte)(a[1].CastToNumber() ?? 0))));
            devs.Set("write_u16", Write("write_u16", (c, a) => mem.WriteU16(Addr(a, 0), (ushort)(a[1].CastToNumber() ?? 0))));
            devs.Set("write_u32", Write("write_u32", (c, a) => mem.WriteU32(Addr(a, 0), unchecked((uint)(a[1].CastToNumber() ?? 0)))));
            devs.Set("write_i32", Write("write_i32", (c, a) => mem.WriteI32(Addr(a, 0), (int)(a[1].CastToNumber() ?? 0))));
            devs.Set("write_f32", Write("write_f32", (c, a) => mem.WriteF32(Addr(a, 0), (float)(a[1].CastToNumber() ?? 0))));
            devs.Set("write_bytes", Write("write_bytes", (c, a) =>
            {
                if (a[1].Type != DataType.String) throw new ScriptRuntimeException("ffxu.dev.write_bytes: bytes must be a string");
                mem.WriteBytes(Addr(a, 0), EncodingLatin1Bytes(a[1].String));
            }));
            if (Hooks != null) Hooks.Wire(m, devs, this);
        }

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
        /// Starts a chunk: a new Mod, Script and environment (the named session's table, when
        /// given) and the chunk's coroutine, not yet resumed. A chunk that does not compile is
        /// done at once with the error.
        /// </summary>
        public EvalCall Begin(string code, double budgetMs, double timeoutMs, int frames = 0, string sessionName = null, string id = null)
        {
            var call = new EvalCall
            {
                Id = id ?? "",
                Budget = ClampBudget(budgetMs),
                Timeout = ClampTimeout(timeoutMs),
                MaxFrames = frames > 0 ? frames : MaxFrames,
                SessionName = string.IsNullOrEmpty(sessionName) ? null : sessionName,
                Clock = Stopwatch.StartNew(),
            };
            if (call.SessionName != null && !_sessions.ContainsKey(call.SessionName) && _sessions.Count >= MaxSessions)
            {
                Fail(call, "eval: too many named sessions (" + MaxSessions.ToString(CultureInfo.InvariantCulture) +
                    " at once; a name in use still works)", "eval: too many named sessions");
                return call;
            }
            var log = call.Result.Log;
            void Capture(string line)
            {
                // Bounded like a reply's strings: one line of a chunk's own making is capped too.
                if (line.Length > EvalJson.MaxString) line = line.Substring(0, EvalJson.MaxString) + "...(truncated)";
                if (log.Count >= MaxLogLines) { call.Dropped++; return; }
                log.Add(line);
            }
            _log = Capture;
            try
            {
                var m = _host.MakeEvalMod(_dev, Capture);
                call.Mod = m;
                _host.PushEvalState(m);
                var script = m.Script;

                // Fresh environment: globals through __index, plus this call's session table.
                var env = new Table(script);
                var meta = new Table(script);
                meta.Set("__index", DynValue.NewTable(script.Globals));
                env.MetaTable = meta;
                if (call.SessionName != null)
                {
                    _sessions.TryGetValue(call.SessionName, out object data);
                    call.SessionTable = ToLuaTable(script, data);
                    env.Set("session", DynValue.NewTable(call.SessionTable));
                }

                DynValue chunk;
                try { chunk = script.LoadString(code ?? "", env, "eval"); }
                catch (InterpreterException e)
                {
                    Fail(call, Message(e), Message(e));
                    return call;
                }
                call.Co = script.CreateCoroutine(chunk);
                return call;
            }
            catch (InterpreterException e) { Fail(call, Message(e), e.DecoratedMessage ?? e.Message); return call; }
            catch (Exception e) { Fail(call, e.GetType().Name + ": " + e.Message, e.ToString()); return call; }
        }

        /// <summary>
        /// Runs one chunk to completion, one slice per frame: <paramref name="stepFrame"/> stands
        /// for a frame between two slices (the tests advance the host state with it; null: the
        /// frames pass without the game moving, as a counted wait needs nothing more).
        /// </summary>
        public EvalResult Run(string code, double budgetMs, double timeoutMs, int frames = 0,
            Action stepFrame = null, string sessionName = null)
        {
            var call = Begin(code, budgetMs, timeoutMs, frames, sessionName);
            while (!call.Done)
            {
                Step(call);
                if (!call.Done) stepFrame?.Invoke();
            }
            return call.Result;
        }

        /// <summary>Ends a call that is waiting with an error of the host's making (the session is quitting).</summary>
        public void Abort(EvalCall call, string reason)
        {
            if (call == null || call.Done) return;
            Fail(call, reason, reason);
        }

        /// <summary>
        /// One slice. The first resumes the chunk; each later one lets one frame pass first: a
        /// counted wait counts down, a wait_until condition is asked, a queued write's outcome
        /// is taken, and the chunk resumes when the wait is over. Never blocks: a wait that is
        /// not over returns with <see cref="EvalCall.Done"/> false for the next frame.
        /// </summary>
        public void Step(EvalCall call)
        {
            if (call == null || call.Done) return;
            var result = call.Result;
            call.Frames++;
            if (call.Frames > call.MaxFrames)
            {
                Fail(call, "eval: too many frames (" + call.MaxFrames.ToString() + " slices)", "eval: too many frames");
                return;
            }
            try
            {
                // A frame has passed since the chunk yielded: before anything else, the script
                // sees this frame's game (a wait_until condition reads ffxu.state first of all).
                if (call.Frames > 1) _host.PushEvalState(call.Mod);
                if (call.Wait != null)
                {
                    if (call.Wait.Write)
                    {
                        string line = TakeWriteResult?.Invoke() ?? "";
                        if (line.Length == 0) { NotYet(call, "waiting for a memory write's outcome"); return; }
                        _log("ffxu.dev: " + line);
                        if (line.StartsWith("eval write refused", StringComparison.Ordinal))
                            throw new ScriptRuntimeException("ffxu.dev: " + line);
                        call.Wait = null;
                    }
                    else if (call.Wait.Condition != null)
                    {
                        bool met;
                        var conditionClock = Stopwatch.StartNew();
                        try { met = _host.EvalCondition(call.Mod, call.Wait.Condition, call.Budget, ref call.LastConditionError); }
                        finally { Timed(call, conditionClock); }
                        if (!met)
                        {
                            NotYet(call, "in ffxu.dev.wait_until" + (call.LastConditionError == null ? "" : " (its last error: " + call.LastConditionError + ")"));
                            return;
                        }
                        call.Wait = null;
                    }
                    else if (--call.WaitLeft > 0)
                    {
                        NotYet(call, "in ffxu.dev.wait");
                        return;
                    }
                    else call.Wait = null;
                }
                bool tripped = false;
                DynValue ret;
                var clock = Stopwatch.StartNew();
                _memory.AtBoundary = true;
                try { ret = _host.EvalResume(call.Mod, call.Co, call.Budget, ref tripped, ref call.Wait); }
                finally
                {
                    _memory.AtBoundary = false;
                    Timed(call, clock); // after a stop too: the slice that was stopped is the one to account
                }
                if (ret != null)
                {
                    // A chunk that returns nothing answers null: MoonSharp's void (and an empty
                    // tuple) is not a list, and must not read as the string "nil" either.
                    bool nothing = ret.Type == DataType.Void
                        || (ret.Type == DataType.Tuple && Array.TrueForAll(ret.Tuple, v => v.Type == DataType.Void));
                    result.ValueJson = EvalJson.ToJson(nothing ? DynValue.Nil : ret, call.Mod.Script);
                    if (call.SessionTable != null && call.SessionName != null)
                    {
                        _sessions[call.SessionName] = EvalJson.ToObject(DynValue.NewTable(call.SessionTable), out bool cut);
                        if (cut) _log?.Invoke(SessionCutLine); // lane B545: the copy is bounded, and says when the cap cut it
                    }
                    result.Ok = true;
                    Finish(call);
                    return;
                }
                if (call.Wait == null)
                {
                    Fail(call, "eval: the chunk stopped without a value", "eval: the chunk stopped without a value");
                    return;
                }
                call.WaitLeft = call.Wait.Frames;
            }
            catch (InterpreterException e) { Fail(call, Message(e), Trace(call.Mod?.Script, e)); }
            catch (Exception e) { Fail(call, e.GetType().Name + ": " + e.Message, e.ToString()); }
        }

        /// <summary>Lane B545: accounts a slice as it ended: its wall time, and how far past its budget the budget check
        /// stopped it (0 when it did not).</summary>
        private static void Timed(EvalCall call, Stopwatch clock)
        {
            call.Result.SliceMs += clock.Elapsed.TotalMilliseconds;
            double over = call.Mod.Budget.OverrunMs;
            if (over > call.Result.OverMs) call.Result.OverMs = over;
        }

        /// <summary>Still waiting after this slice: the wall-clock timeout is the only way out of an endless wait.</summary>
        private void NotYet(EvalCall call, string where)
        {
            if (call.Clock.Elapsed.TotalMilliseconds > call.Timeout)
            {
                // The error of a wait_until's condition is in that wait's own "where" (the slice that saw it):
                // a later wait is not blamed for it.
                Fail(call, "eval: timed out after " + call.Timeout.ToString("0") + " ms " + where,
                    "eval: timed out after " + call.Timeout.ToString("0") + " ms");
            }
        }

        private static string Message(InterpreterException e) =>
            string.IsNullOrEmpty(e.DecoratedMessage) ? e.Message : e.DecoratedMessage;

        /// <summary>
        /// An error with the call stack it was raised on, as debug.traceback prints it: one line a frame,
        /// innermost first. The interpreter hands the position over with the exception (a script's error and
        /// a budget stop alike; a chunk that does not compile has neither) and keeps one for a lower frame
        /// only sometimes (its source ref of the instruction after the call): a frame without one is named,
        /// not placed, and nothing is made up for it. Bounded: <see cref="MaxTraceFrames"/> frames, then
        /// how many more.
        /// </summary>
        internal static string Trace(Script script, InterpreterException e)
        {
            string head = EvalJson.Cut(Message(e), MaxErrorChars);
            var stack = e.CallStack;
            if (stack == null || stack.Count == 0) return head;
            var sb = new StringBuilder(head).Append("\nstack traceback:");
            int shown = 0;
            foreach (var frame in stack)
            {
                if (shown == MaxTraceFrames)
                {
                    sb.Append("\n\t... (").Append(stack.Count - shown).Append(" more)");
                    break;
                }
                string name = frame.RetAddress < 0 ? "main chunk" : frame.Address < 0 ? HostName(frame.Name)
                    : frame.Name == null ? "function (anonymous)" : "function '" + EvalJson.Cut(frame.Name, 256) + "'";
                string where = Where(script, frame.Location);
                sb.Append("\n\t");
                if (where.Length != 0) sb.Append(where).Append(": ");
                sb.Append("in ").Append(name);
                shown++;
            }
            return EvalJson.Cut(sb.ToString(), MaxTraceChars);
        }

        /// <summary>
        /// A host function's frame: its Lua name when it has one, never the name the C# compiler gave a
        /// callback that was not named.
        /// </summary>
        private static string HostName(string name) =>
            name == null || (name.Length > 3 && name[0] == '<' && name.Contains(">b__"))
                ? "function (host)"
                : "function '" + EvalJson.Cut(name, 256) + "'";

        /// <summary>
        /// A frame's position in the script's terms: nothing when the interpreter kept none (or the source
        /// is one the script does not list), which is the frame's answer, not a lost reply.
        /// </summary>
        private static string Where(Script script, MoonSharp.Interpreter.Debugging.SourceRef location)
        {
            if (location == null || script == null) return "";
            if (location.SourceIdx < 0 || location.SourceIdx >= script.SourceCodeCount) return "";
            return location.FormatLocation(script);
        }

        /// <summary>Frames of a Lua call stack a traceback shows; the most an error, and a traceback, may be long.</summary>
        public const int MaxTraceFrames = 64, MaxErrorChars = EvalJson.MaxString, MaxTraceChars = 4 * EvalJson.MaxString;

        private void Fail(EvalCall call, string error, string traceback)
        {
            call.Result.Ok = false;
            // Bounded like a reply's strings: the message is the script's own, the stack can be deep.
            call.Result.Error = EvalJson.Cut(error, MaxErrorChars);
            call.Result.Traceback = EvalJson.Cut(string.IsNullOrEmpty(traceback) ? error : traceback, MaxTraceChars);
            Finish(call);
        }

        private void Finish(EvalCall call)
        {
            call.Done = true;
            call.Result.Frames = call.Frames;
            call.Result.Ms = call.Clock.Elapsed.TotalMilliseconds;
            _log = null;
            if (call.Dropped > 0)
                call.Result.Log.Add("eval: " + call.Dropped.ToString(CultureInfo.InvariantCulture) +
                    " more log lines were dropped (a reply holds " + MaxLogLines.ToString(CultureInfo.InvariantCulture) + ")");
            if (call.Mod != null) _host.DropEvalMod(call.Mod);
        }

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

    /// <summary>The live shortcuts behind ffxu.dev (warp, win, speed, pause, step, tap, menu, shot). Null hooks: no shortcuts.</summary>
    public sealed class EvalDevHooks
    {
        public Func<int, int, string> Warp;        // map, entrance -> refusal or null
        public Func<string> WinBattle;             // -> refusal or null
        public Func<double, string> Speed;         // -> refusal or null
        public Func<bool, string> Pause;           // -> refusal or null
        public Func<uint, string> Step;            // updates -> refusal or null
        public Func<string, string> Tap;           // key name -> refusal or null
        public Func<bool, string> Menu;            // open or close the Esc menu -> refusal or null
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
            if (Menu != null) devs.Set("menu", DynValue.NewCallback((c, a) => Answer(Menu(a[0].Type != DataType.Boolean || a[0].Boolean)), "menu"));
            if (Shot != null) devs.Set("shot", DynValue.NewCallback((c, a) => Answer(Shot(a[0].Type == DataType.String ? a[0].String : "eval.png")), "shot"));
        }

        private static DynValue Answer(string refusal) =>
            refusal == null ? DynValue.True : DynValue.NewTuple(new[] { DynValue.False, DynValue.NewString(refusal) });
    }
}
