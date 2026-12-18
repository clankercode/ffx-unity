// FFXU (lane B62, lua-mods): the time budget of one call into a mod. Lane B396: host work inside a call is credited.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Debugging;

namespace FFXU.Modding
{
    /// <summary>
    /// Stops a mod's Lua call that runs past its budget, so a runaway loop can't hang a frame. MoonSharp asks an attached
    /// debugger <see cref="IsPauseRequested"/> before every instruction; this one counts them, reads the clock every
    /// <see cref="ClockEvery"/>, and once the call is over its time (having done at least <see cref="FreeSteps"/> of work)
    /// or its instruction limit throws a
    /// <see cref="ScriptRuntimeException"/> at every following instruction. A <c>pcall</c> in the mod catches the first
    /// throw at most for its own level: each later instruction throws again, so the call unwinds to FFXU, which then
    /// disables the mod. Outside a call (<see cref="Begin"/> not called) nothing is limited.
    /// </summary>
    public sealed class ModBudget : IDebugger
    {
        /// <summary>How many instructions run between two reads of the clock.</summary>
        public const int ClockEvery = 256;
        /// <summary>An instruction limit far above any budget's time, in case the clock is not moving.</summary>
        public const long MostInstructions = 50_000_000;
        /// <summary>The work (in <see cref="Steps"/>) a call may always do, however long the clock says it took: a call
        /// that has done less was held up by the host (a garbage collection, the JIT compiling a path, a loaded CPU), not
        /// by its own work, and is not stopped for it (lane B91: a GC pause on a busy box stopped a 200-instruction
        /// update). An endless loop passes this in well under a millisecond.</summary>
        public const long FreeSteps = 20_000;

        private static readonly DebuggerAction Run = new DebuggerAction { Action = DebuggerAction.ActionType.Run };
        private static readonly List<DynamicExpression> NoWatches = new List<DynamicExpression>();
        /// <summary>The most host time (lane B396) one call may be credited back: FFXU's own work inside a mod's call
        /// (building a result table, wrapping it read-only) does not count against the mod, up to this much a call, so a
        /// mod that loops on a host call still meets its deadline. A field, not a constant, so the tests can set it to 0.</summary>
        public static double MostHostCreditMs = 50;
        /// <summary>Review B396: the steps each host call (an outermost <see cref="BeginHost"/>..<see cref="EndHost"/>)
        /// charges the mod for its Lua side, about what the read-only prelude's instructions cost before B396. A mod
        /// that only calls host functions in a loop so passes <see cref="FreeSteps"/> and must meet its deadline; one
        /// large host call (a scan's whole result) stays a few steps.</summary>
        public const long HostCallSteps = 16;

        private long _deadline, _instructions, _limit, _nativeSteps, _hostStart, _hostCredit, _mostHostCredit;
        private int _untilClock, _hostDepth;
        private bool _active, _byLimit;

        /// <summary>The last call ran past its budget (cleared by <see cref="Begin"/>).</summary>
        public bool Tripped { get; private set; }
        /// <summary>
        /// Lane B545: the last call was stopped by its instruction limit, not by its time (a clock that did not move, or
        /// an interpreter faster than the limit assumes). False while the time stopped it.
        /// </summary>
        public bool TrippedByLimit => Tripped && _byLimit;
        /// <summary>
        /// Lane B545: how far past its deadline, in milliseconds, the last call's stop came: between the budget's limit
        /// and the instruction the stop was raised at. 0 when the call was not stopped for its time. Measured against
        /// the deadline as it stood (host time credited back by lane B396 moved it).
        /// </summary>
        public double OverrunMs { get; private set; }
        /// <summary>
        /// Lane B545: the most host time this one call is credited back (lane B396); null: <see cref="MostHostCreditMs"/>.
        /// Eval sets 0: its host calls are the script's own work, so a loop on them must still meet its budget, where a
        /// mod's loop on a host call gets the host's own time back.
        /// </summary>
        public double? HostCreditLimitMs { get; set; }
        /// <summary>The budget of the call that runs now, in milliseconds.</summary>
        public double BudgetMs { get; private set; }
        /// <summary>The work the last call did, in steps: its Lua instructions plus its native work (<see cref="Check"/>,
        /// one per 256 native steps, and <see cref="Charge"/> for heavy native calls). A count, so the tests that a
        /// runaway call was cut off don't depend on the machine's load (lane B91: the wall-clock assertion flaked under load).</summary>
        public long Steps => _instructions + _nativeSteps;

        /// <summary>
        /// Starts a call's budget. <paramref name="limit"/> is the instruction limit it stops at should its clock not
        /// run out first (lane B545: eval, whose budgets run to 2000 ms, passes a higher one than a mod's).
        /// </summary>
        public void Begin(double milliseconds, long limit = MostInstructions)
        {
            BudgetMs = milliseconds;
            _deadline = Stopwatch.GetTimestamp() + (long)(milliseconds * Stopwatch.Frequency / 1000.0);
            _instructions = 0;
            _nativeSteps = 0;
            _limit = limit;
            _untilClock = ClockEvery;
            _hostDepth = 0;
            _hostCredit = 0;
            _mostHostCredit = (long)((HostCreditLimitMs ?? MostHostCreditMs) * Stopwatch.Frequency / 1000.0);
            Tripped = false;
            _byLimit = false;
            OverrunMs = 0;
            _active = true;
        }

        public void End() { _active = false; _hostDepth = 0; }

        /// <summary>Lane B396: FFXU's own work inside the mod's call starts (building a value the API returns, wrapping
        /// it read-only). Until the matching <see cref="EndHost"/> no instruction or native step is counted, and the time
        /// it took is added to the call's deadline (at most <see cref="MostHostCreditMs"/> a call). Nests. Never run a
        /// mod's own function inside it.</summary>
        public void BeginHost()
        {
            if (!_active) return;
            if (_hostDepth++ == 0) _hostStart = Stopwatch.GetTimestamp();
        }

        /// <summary>Lane B396: the host work begun by <see cref="BeginHost"/> ends; its time is credited to the call.</summary>
        public void EndHost()
        {
            if (!_active || _hostDepth == 0) return;
            if (--_hostDepth > 0) return;
            // review B396: the call into the host is the mod's own step; past FreeSteps the next instruction reads the
            // clock, so a loop of host calls cannot run 256 instructions' worth of host work past its deadline
            _nativeSteps += HostCallSteps;
            if (Steps >= FreeSteps) _untilClock = 1;
            long spent = Stopwatch.GetTimestamp() - _hostStart;
            long credit = Math.Min(spent, _mostHostCredit - _hostCredit);
            if (credit <= 0) return;
            _hostCredit += credit;
            _deadline += credit;
        }

        /// <summary>Whether the call may still be excused for time over its deadline: it has done under
        /// <see cref="FreeSteps"/> of work (lane B91).</summary>
        private bool Excused => Steps < FreeSteps;

        /// <summary>Lane B396: host work is running inside the call (nothing is counted).</summary>
        public bool InHost => _active && _hostDepth > 0;

        /// <summary>Lane B396: the host time credited to the call that runs now (or ran last), in milliseconds.</summary>
        public double HostCreditMs => _hostCredit * 1000.0 / Stopwatch.Frequency;

        /// <summary>A call is running under this budget (review B134: host helpers called from inside a mod's call must
        /// not start or end the budget of the call around them).</summary>
        public bool Active => _active;

        /// <summary>Checks the deadline inside a long-running native helper (pattern matching, table.concat).</summary>
        public void Check() => Charge(ClockEvery);

        /// <summary>Accounts for <paramref name="steps"/> of native work (large strings, window specs, file checks) and
        /// enforces the deadline once <see cref="FreeSteps"/> is passed, so slow native calls cannot hide behind FreeSteps.</summary>
        public void Charge(long steps)
        {
            if (!_active || steps <= 0 || _hostDepth > 0) return;
            _nativeSteps += steps;
            long now = Stopwatch.GetTimestamp();
            if (!Tripped && Steps < _limit && (Excused || now < _deadline)) return;
            throw Over(!Tripped && Steps >= _limit, now);
        }

        public bool IsPauseRequested()
        {
            if (!_active) return false;
            if (Tripped) throw Stop();
            if (_hostDepth > 0) return false; // lane B396: FFXU's own Lua (the read-only prelude) is not the mod's work
            ++_instructions;
            if (--_untilClock > 0 && _instructions < _limit) return false;
            _untilClock = ClockEvery;
            long now = Stopwatch.GetTimestamp();
            if (Steps < _limit && (Excused || now < _deadline)) return false;
            throw Over(_instructions >= _limit, now);
        }

        /// <summary>
        /// Lane B545: the stop of the call whose budget tripped (<see cref="Tripped"/>), to throw again where no
        /// exception is at hand: a call that returned although its budget stopped it.
        /// </summary>
        public ScriptRuntimeException Stop() => Over(_byLimit, 0);

        /// <summary>
        /// The stop of a call that ran past what it was given, thrown at every following instruction until the call has
        /// unwound. The first throw says which limit stopped it (lane B545): its time (<see cref="BudgetMs"/>) or its
        /// instruction limit, and when it is time, how far past the deadline the stop came (<see cref="OverrunMs"/>).
        /// </summary>
        private ScriptRuntimeException Over(bool byLimit, long now = 0)
        {
            if (!Tripped)
            {
                _byLimit = byLimit;
                OverrunMs = byLimit ? 0 : Math.Max(0, (now - _deadline) * 1000.0 / Stopwatch.Frequency);
                Tripped = true;
            }
            return _byLimit
                ? new ScriptRuntimeException(
                    $"stopped: ran past its {_limit.ToString("N0", CultureInfo.InvariantCulture)}-instruction limit before its {BudgetMs:0.#} ms budget ran out")
                    { DoNotDecorateMessage = false, Uncatchable = true }
                : new ScriptRuntimeException($"stopped: ran longer than its {BudgetMs:0.#} ms budget") { DoNotDecorateMessage = false, Uncatchable = true };
        }

        // The rest of IDebugger: no source or byte-code debugging, nothing watched, always run on.
        public DebuggerCaps GetDebuggerCaps() => 0;
        public void SetDebugService(DebugService debugService) { }
        public void SetSourceCode(SourceCode sourceCode) { }
        public void SetByteCode(string[] byteCode) { }
        public bool SignalRuntimeException(ScriptRuntimeException ex) => false;
        public DebuggerAction GetAction(int ip, SourceRef sourceref) => Run;
        public void SignalExecutionEnded() { }
        public void Update(WatchType watchType, IEnumerable<WatchItem> items) { }
        public List<DynamicExpression> GetWatchItems() => NoWatches;
        public void RefreshBreakpoints(IEnumerable<SourceRef> refs) { }
    }
}
