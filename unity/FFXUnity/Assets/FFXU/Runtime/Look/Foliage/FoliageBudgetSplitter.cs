#nullable enable
// FFXU (lane B83, frame-leftovers): time-budgeted per-frame work splitter for foliage room set-up.
using System;
using System.Diagnostics;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>
    /// Splits a sequence of main-thread work items across frames under a per-frame millisecond budget
    /// (default 2 ms). Always executes at least one item per frame while work remains so heavy single items
    /// never stall, and stops as soon as the frame's elapsed time reaches the budget.
    /// </summary>
    public sealed class FoliageBudgetSplitter
    {
        public const double DefaultBudgetMs = 2.0;

        private readonly Func<double> _clockMs;
        private int _total;
        private int _next;
        private Action<int>? _step;

        public double BudgetMs { get; }
        public int TotalItems => _total;
        public int CompletedItems => _next;
        public int RemainingItems => Math.Max(0, _total - _next);
        public int FramesUsed { get; private set; }
        public double TotalWorkMs { get; private set; }
        public double MaxFrameWorkMs { get; private set; }
        public bool IsDone => _next >= _total;

        public FoliageBudgetSplitter(double budgetMs = DefaultBudgetMs, Func<double>? clockMs = null)
        {
            BudgetMs = budgetMs > 0 ? budgetMs : DefaultBudgetMs;
            _clockMs = clockMs ?? DefaultClockMs;
        }

        private static double DefaultClockMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        public void Begin(int totalItems, Action<int> runItem)
        {
            _total = Math.Max(0, totalItems);
            _next = 0;
            _step = runItem;
            FramesUsed = 0;
            TotalWorkMs = 0;
            MaxFrameWorkMs = 0;
        }

        public void Reset()
        {
            _total = 0;
            _next = 0;
            _step = null;
            FramesUsed = 0;
            TotalWorkMs = 0;
            MaxFrameWorkMs = 0;
        }

        /// <summary>Runs items until all finish or <see cref="BudgetMs"/> elapses. Returns items run this frame.</summary>
        public int Step() => Step(BudgetMs);

        /// <summary>Runs items under an explicit millisecond budget for this frame. Returns items run.</summary>
        public int Step(double frameBudgetMs)
        {
            if (_next >= _total || _step == null) return 0;
            double start = _clockMs();
            int ran = 0;
            while (_next < _total)
            {
                _step(_next);
                _next++;
                ran++;
                if (_clockMs() - start >= frameBudgetMs) break;
            }
            double frameMs = Math.Max(0.0, _clockMs() - start);
            FramesUsed++;
            TotalWorkMs += frameMs;
            if (frameMs > MaxFrameWorkMs) MaxFrameWorkMs = frameMs;
            return ran;
        }
    }
}
