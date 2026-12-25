// FFXU (lane B396, primer-scan-budget): mod API version 23 — long work as a task resumed once a frame
// (ffxu.task), the saves that hold given primers ranked on the host (ffxu.primers.holding), and the rule that host work
// inside a call is not the mod's (ModBudget.BeginHost): ffxu.primers.last()'s per-save rows are built lazily, on read.
using System;
using System.Collections.Generic;
using FFXU.Runtime.Saves;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>The most tasks one mod may run at once (<c>ffxu.task</c>).</summary>
        public const int MaxTasksPerMod = 8;
        /// <summary>The most rows <c>ffxu.primers.holding</c> hands back.</summary>
        public const int MaxHoldingRows = 64;
        /// <summary>Lane B396: the budget-stop line on the Mods page, the toast and the log (its plain words).</summary>
        public const string TookTooLong = "took too long and was stopped; see Mods › Logs";

        internal sealed class ModTask
        {
            internal DynValue Co;
            internal int Resumes;
        }

        public sealed partial class Mod
        {
            internal readonly List<ModTask> Tasks = new List<ModTask>();
            /// <summary>The tasks running now (for the tests).</summary>
            public int TaskCount => Tasks.Count;
            /// <summary>How often task <paramref name="i"/> was resumed (the tests).</summary>
            public int TaskResumes(int i) => Tasks[i].Resumes;
            /// <summary>Lane B396: the mod was stopped for its time budget (the page and toast say it plainly).</summary>
            public bool StoppedForBudget;
        }

        private void Api23(Mod m, Table ffxu)
        {
            ffxu.Set("task", DynValue.NewCallback((c, a) => TaskCall(m, a), "task"));
            // ffxu.yield(): the same function as coroutine.yield, so a task reads `ffxu.yield()` between slices
            var co = m.Script.Globals.Get("coroutine");
            if (co.Type == DataType.Table) ffxu.Set("yield", co.Table.Get("yield"));
        }

        private void Api23Primers(Mod m, Table primers)
        {
            primers.Set("holding", DynValue.NewCallback((c, a) => PrimerHolding(m, a), "holding"));
        }

        private void StopApi23(Mod m)
        {
            m.Tasks.Clear();
        }

        // ---- ffxu.task(fn) ------------------------------------------------------------------------------------------

        private DynValue TaskCall(Mod m, CallbackArguments a)
        {
            var fn = a.Count > 0 ? a[0] : DynValue.Nil;
            if (fn.Type != DataType.Function)
                throw new ScriptRuntimeException("ffxu.task: expected a Lua function");
            if (m.Tasks.Count >= MaxTasksPerMod)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString($"{MaxTasksPerMod} tasks are already running"));
            m.Tasks.Add(new ModTask { Co = m.Script.CreateCoroutine(fn) });
            return DynValue.True;
        }

        /// <summary>The tasks every mod runs now (for the tests and the runtime's frame).</summary>
        public int TasksRunning
        {
            get
            {
                int n = 0;
                foreach (var m in _mods) n += m.Tasks.Count;
                return n;
            }
        }

        /// <summary>Review B396: the most time all mods' tasks together may take in one frame, in milliseconds. Each
        /// resume still has its own event budget; once the tasks of a frame have used this much, the rest wait for the
        /// next frame (8 tasks a mod, each up to its 4 ms, would otherwise cost a frame tens of milliseconds every frame).
        /// A field so the tests can make it small.</summary>
        public static double TaskFrameBudgetMs = 4;

        /// <summary>The (mod, task) the next frame's round starts at, so a frame's cap never starves the same tasks.</summary>
        private int _taskTurnMod, _taskTurn;
        /// <summary>The tasks resumed in the last frame (the tests).</summary>
        public int TasksResumedLastFrame { get; private set; }

        /// <summary>
        /// Lane B396: the runtime calls this once a frame. Each task of each running mod is resumed at most once, on its
        /// own budget (<see cref="EventBudgetMs"/>): a task that yields goes on next frame, one that returns is done, one
        /// that errs or runs past its budget stops its mod as any handler does. Review B396: all tasks together stop for
        /// the frame once they have used <see cref="TaskFrameBudgetMs"/>; the next frame starts where this one stopped.
        /// </summary>
        public void ResumeTasks()
        {
            TasksResumedLastFrame = 0;
            int mods = _mods.Count;
            if (mods == 0) return;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long most = (long)(TaskFrameBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            // a round goes from the turn to the last mod's last task; a frame whose cap ends the round early leaves the
            // turn where it stopped, and the round after a finished one starts again from the first mod
            int firstMod = _taskTurnMod < mods ? _taskTurnMod : 0;
            for (int i = firstMod; i < mods; i++)
            {
                var m = _mods[i];
                if (!m.Running || m.Tasks.Count == 0) continue;
                PushState(m);
                for (int t = i == firstMod ? _taskTurn : 0; t < m.Tasks.Count && m.Running; t++)
                {
                    if (TasksResumedLastFrame > 0 && System.Diagnostics.Stopwatch.GetTimestamp() - start >= most)
                    {
                        _taskTurnMod = i;
                        _taskTurn = t;
                        return;
                    }
                    var task = m.Tasks[t];
                    task.Resumes++;
                    TasksResumedLastFrame++;
                    bool done = ResumeTask(m, task);
                    if (!m.Running) break;
                    if (done) { m.Tasks.RemoveAt(t); t--; }
                }
            }
            _taskTurnMod = 0;
            _taskTurn = 0;
        }

        private bool ResumeTask(Mod m, ModTask task)
        {
            var co = task.Co.Coroutine;
            long telemetryStart = FFXU.Runtime.TelemetryProbe.Begin();
            m.Budget.Begin(EventBudgetMs);
            try
            {
                m.Runs++; // review B485: the mod's own code ran
                using (Player.Enter(null)) co.Resume(); // a task runs on by itself: no press of the player's
                if (m.Budget.Tripped) { Fail(m, Describe(m, null, "task")); return true; }
                return co.State == CoroutineState.Dead;
            }
            catch (InterpreterException e) { Fail(m, Describe(m, e, "task")); return true; }
            catch (Exception e) { Fail(m, $"task: {e.GetType().Name}: {e.Message}"); return true; }
            finally
            {
                m.Budget.End();
                if (telemetryStart != 0L)
                {
                    long dt = System.Diagnostics.Stopwatch.GetTimestamp() - telemetryStart;
                    if (dt > 0L) m.FrameTicks += dt;
                }
            }
        }

        // ---- ffxu.primers.holding(mask[, most]) --------------------------------------------------------------------

        private static readonly Comparison<(int Index, int Count)> ByCountThenIndex =
            (x, y) => x.Count != y.Count ? y.Count.CompareTo(x.Count) : x.Index.CompareTo(y.Index);

        /// <summary>
        /// The saves of the last scan that hold any of the primers in <c>mask</c>, the save holding the most first, at most
        /// <c>most</c> (default 8, up to <see cref="MaxHoldingRows"/>): <c>{ total, rows = { { index, name, count, mask }, ... } }</c>.
        /// The ranking runs on the host (one pass over the saves), so a mod's cost does not grow with the saves.
        /// </summary>
        private DynValue PrimerHolding(Mod m, CallbackArguments a)
        {
            if (a.Count < 1 || a[0].Type != DataType.Number)
                throw new ScriptRuntimeException("ffxu.primers.holding: expected (mask[, most])");
            uint want = (uint)((long)a[0].Number) & Primers.All;
            int most = 8;
            if (a.Count > 1 && !a[1].IsNil())
            {
                if (a[1].Type != DataType.Number) throw new ScriptRuntimeException("ffxu.primers.holding: most must be a number");
                most = Math.Max(1, Math.Min(MaxHoldingRows, (int)a[1].Number));
            }
            if (_services is not IModPrimers primers) return PrimersUnavailableAnswer;
            var result = primers.TakeFinishedPrimerScan(true);
            if (result == null) return DynValue.Nil;
            if (m.Budget.Active) m.Budget.BeginHost();
            try
            {
                var best = new List<(int Index, int Count)>(most + 1);
                int total = 0;
                var saves = result.Saves;
                for (int i = 0; i < saves.Count; i++)
                {
                    int n = Primers.Count(saves[i].Bits & want);
                    if (n == 0) continue;
                    total++;
                    // keep the best `most` in order: an insertion into a short list, no sort of every save
                    if (best.Count == most && ByCountThenIndex(best[most - 1], (i, n)) <= 0) continue;
                    int at = best.Count;
                    while (at > 0 && ByCountThenIndex(best[at - 1], (i, n)) > 0) at--;
                    best.Insert(at, (i, n));
                    if (best.Count > most) best.RemoveAt(most);
                }
                var rows = new Table(m.Script);
                for (int r = 0; r < best.Count; r++)
                {
                    var save = saves[best[r].Index];
                    var row = new Table(m.Script);
                    row.Set("index", DynValue.NewNumber(best[r].Index + 1));
                    row.Set("name", DynValue.NewString(save.Name));
                    row.Set("count", DynValue.NewNumber(best[r].Count));
                    row.Set("mask", DynValue.NewNumber(save.Bits & want));
                    rows.Set(r + 1, ReadOnly(m, row, "ffxu.primers.holding().rows[" + (r + 1) + "]"));
                }
                var t = new Table(m.Script);
                t.Set("total", DynValue.NewNumber(total));
                t.Set("rows", ReadOnly(m, rows, "ffxu.primers.holding().rows"));
                return ReadOnly(m, t, "ffxu.primers.holding()");
            }
            finally { if (m.Budget.Active) m.Budget.EndHost(); }
        }

        // ---- ffxu.primers.last() for API 23: the scalars at once, the per-save and per-primer lists on read ----------

        /// <summary>
        /// The rest of <c>ffxu.primers.last()</c> for a mod of API 23 and later (<paramref name="t"/> holds the scalars):
        /// <c>saves</c> and each <c>holders[n]</c> are lazy lists (<see cref="LazyList"/>), so a scan of thousands of saves
        /// costs a handler nothing until it reads a row, and each row it reads is host work. Same shape and values as
        /// before; <c>best</c> is short and built at once.
        /// </summary>
        private DynValue PrimerResultTableLazy(Mod m, PrimerScanResult result, Table t)
        {
            var script = m.Script;
            var rows = result.Saves;
            t.Set("saves", LazyList(m, rows.Count, i =>
            {
                var row = rows[i - 1];
                var e = new Table(script);
                e.Set("name", DynValue.NewString(row.Name));
                e.Set("book", DynValue.NewString(row.Book));
                e.Set("slot", DynValue.NewNumber(row.Slot));
                e.Set("mask", DynValue.NewNumber(row.Bits));
                e.Set("count", DynValue.NewNumber(row.Count));
                return ReadOnly(m, e, "ffxu.primers.last().saves[" + i + "]");
            }, "ffxu.primers.last().saves"));
            var best = new Table(script);
            for (int i = 0; i < result.Best.Length; i++) best.Set(i + 1, DynValue.NewNumber(result.Best[i] + 1));
            t.Set("best", ReadOnly(m, best, "ffxu.primers.last().best"));
            var holders = new Table(script);
            for (int n = 0; n < Primers.Letters; n++)
            {
                int[] held = n < result.Holders.Length ? result.Holders[n] : Array.Empty<int>();
                holders.Set(n + 1, LazyList(m, held.Length, i => DynValue.NewNumber(held[i - 1] + 1),
                    "ffxu.primers.last().holders[" + (n + 1) + "]"));
            }
            t.Set("holders", ReadOnly(m, holders, "ffxu.primers.last().holders"));
            return ReadOnly(m, t, "ffxu.primers.last()");
        }

        // ---- lazy lists for ffxu.primers.last() (the class fix: no O(saves) work up front) -------------------------

        /// <summary>
        /// A read-only Lua list of <paramref name="count"/> entries whose entry i (1-based) is built by
        /// <paramref name="make"/> on first read and kept: <c>#</c>, indexing, <c>ipairs</c> and <c>pairs</c> work as on a
        /// plain list, and nothing is built for entries never read. Building an entry is host work (credited).
        /// </summary>
        private DynValue LazyList(Mod m, int count, Func<int, DynValue> make, string what)
        {
            var script = m.Script;
            var cache = new Table(script);
            var len = DynValue.NewNumber(count);
            Func<int, DynValue> get = i =>
            {
                if (i < 1 || i > count) return DynValue.Nil;
                var v = cache.RawGet(i);
                if (v != null && !v.IsNil()) return v;
                if (m.Budget.Active) m.Budget.BeginHost();
                try { v = make(i); }
                finally { if (m.Budget.Active) m.Budget.EndHost(); }
                cache.Set(i, v);
                return v;
            };
            var next = DynValue.NewCallback((c, a) =>
            {
                int i = a.Count > 1 && a[1].Type == DataType.Number ? (int)a[1].Number + 1 : 1;
                if (i > count) return DynValue.Nil;
                return DynValue.NewTuple(DynValue.NewNumber(i), get(i));
            }, "next");
            var proxy = new Table(script);
            var meta = new Table(script);
            meta.Set("__index", DynValue.NewCallback((c, a) =>
                a.Count > 1 && a[1].Type == DataType.Number && Math.Floor(a[1].Number) == a[1].Number ? get((int)a[1].Number) : DynValue.Nil, "__index"));
            meta.Set("__newindex", DynValue.NewCallback((c, a) => throw new ScriptRuntimeException(what + " is read-only"), "__newindex"));
            meta.Set("__len", DynValue.NewCallback((c, a) => len, "__len"));
            var iter = DynValue.NewCallback((c, a) => DynValue.NewTuple(next, DynValue.NewTable(proxy), DynValue.NewNumber(0)), "__ipairs");
            meta.Set("__ipairs", iter);
            meta.Set("__pairs", DynValue.NewCallback((c, a) => DynValue.NewTuple(next, DynValue.NewTable(proxy), DynValue.Nil), "__pairs"));
            meta.Set("__metatable", DynValue.False);
            proxy.MetaTable = meta;
            return DynValue.NewTable(proxy);
        }
    }
}
