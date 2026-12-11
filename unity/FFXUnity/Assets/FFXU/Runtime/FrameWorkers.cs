// FFXU (lane B235, pool-black): dedicated background worker threads for frame and room-reveal work.
// Keeps room/model loading, texture decoding, hand smoothing, foliage setup and 3D room rebuilds off the shared
// .NET thread pool so a filled pool cannot stall room reveal or leave a black curtain over the window.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace FFXU.Runtime
{
    /// <summary>
    /// A small fixed-size pool of dedicated background threads (<see cref="Thread.IsThreadPoolThread"/> is false) that
    /// executes work independently of the shared .NET <see cref="ThreadPool"/>.
    /// <para>
    /// Continuations on returned tasks never use <see cref="TaskCreationOptions.RunContinuationsAsynchronously"/>:
    /// an <c>await</c> started on Unity's main thread posts straight back to <c>UnitySynchronizationContext</c>, while
    /// a <c>ConfigureAwait(false)</c> or non-context continuation runs on the worker thread itself, so neither the work
    /// nor its completion ever waits on the .NET thread pool.
    /// </para>
    /// </summary>
    internal sealed class FrameWorkerPool : IDisposable
    {
        private readonly struct WorkItem
        {
            internal readonly Action Run;
            internal readonly Action Cancel;

            internal WorkItem(Action run, Action cancel)
            {
                Run = run;
                Cancel = cancel;
            }
        }

        private readonly object _gate = new();
        private readonly Queue<WorkItem> _queue = new();
        private readonly Thread[] _threads;
        private bool _started;
        private bool _disposed;

        internal int WorkerCount => _threads.Length;

        internal FrameWorkerPool(int workerCount, string namePrefix = "FFXU frame worker")
        {
            if (workerCount < 1) workerCount = 1;
            _threads = new Thread[workerCount];
            for (int i = 0; i < workerCount; i++)
            {
                int index = i + 1;
                _threads[i] = new Thread(WorkerLoop)
                {
                    IsBackground = true,
                    Name = $"{namePrefix} {index}",
                };
            }
        }

        internal Task<T> Run<T>(Func<T> work, CancellationToken cancel = default)
        {
            if (work == null) throw new ArgumentNullException(nameof(work));
            if (cancel.IsCancellationRequested) return Task.FromCanceled<T>(cancel);

            var tcs = new TaskCompletionSource<T>();
            // 0 = queued, 1 = running, 2 = canceled before start.
            // Only unstarted queued items cancel out-of-band; once running, completion waits for work() to finish
            // (matching Task.Run so callers like FoliageRuntime.DisposeStaged never free buffers while a worker reads them).
            int state = 0;
            CancellationTokenRegistration reg = default;
            if (cancel.CanBeCanceled)
            {
                reg = cancel.Register(() =>
                {
                    if (Interlocked.CompareExchange(ref state, 2, 0) == 0)
                        tcs.TrySetCanceled(cancel);
                });
            }

            if (Volatile.Read(ref state) != 0)
                return tcs.Task;

            void CancelQueued()
            {
                if (Interlocked.CompareExchange(ref state, 2, 0) == 0)
                {
                    reg.Dispose();
                    tcs.TrySetCanceled(cancel);
                }
            }

            void Execute()
            {
                if (Interlocked.CompareExchange(ref state, 1, 0) != 0)
                    return;
                reg.Dispose();
                try
                {
                    if (cancel.IsCancellationRequested) { tcs.TrySetCanceled(cancel); return; }
                    T result = work();
                    tcs.TrySetResult(result);
                }
                catch (OperationCanceledException oce)
                {
                    if (cancel.IsCancellationRequested && oce.CancellationToken == cancel)
                        tcs.TrySetCanceled(cancel);
                    else
                        tcs.TrySetException(oce);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }

            if (!Enqueue(new WorkItem(Execute, CancelQueued)))
                CancelQueued();

            return tcs.Task;
        }

        internal Task Run(Action work, CancellationToken cancel = default)
        {
            if (work == null) throw new ArgumentNullException(nameof(work));
            return Run(() => { work(); return true; }, cancel);
        }

        private bool Enqueue(WorkItem item)
        {
            lock (_gate)
            {
                if (_disposed) return false;
                if (!_started)
                {
                    _started = true;
                    for (int i = 0; i < _threads.Length; i++) _threads[i].Start();
                }
                _queue.Enqueue(item);
                Monitor.Pulse(_gate);
                return true;
            }
        }

        private void WorkerLoop()
        {
            while (true)
            {
                WorkItem item;
                lock (_gate)
                {
                    while (_queue.Count == 0 && !_disposed)
                        Monitor.Wait(_gate);
                    if (_disposed) return;
                    item = _queue.Dequeue();
                }
                item.Run();
            }
        }

        public void Dispose()
        {
            bool started;
            List<WorkItem>? pending = null;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                started = _started;
                if (_queue.Count > 0)
                {
                    pending = new List<WorkItem>(_queue);
                    _queue.Clear();
                }
                Monitor.PulseAll(_gate);
            }
            if (pending != null)
            {
                for (int i = 0; i < pending.Count; i++)
                    pending[i].Cancel();
            }
            if (!started) return;
            long deadline = Stopwatch.GetTimestamp() + (long)(2.0 * Stopwatch.Frequency);
            for (int i = 0; i < _threads.Length; i++)
            {
                if (!_threads[i].IsAlive || ReferenceEquals(_threads[i], Thread.CurrentThread)) continue;
                int remainMs = (int)Math.Max(0, (deadline - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency);
                _threads[i].Join(remainMs);
            }
        }
    }

    /// <summary>
    /// Shared dedicated worker pool for frame, room-reveal and rendering-adjacent background tasks.
    /// Keeps them isolated from the .NET <see cref="ThreadPool"/> so blocking I/O or external work that fills the pool
    /// cannot stall room loads, texture decoding, foliage reveal or UI updates.
    /// </summary>
    internal static class FrameWorkers
    {
        internal static int DefaultWorkerCount(int processorCount) => Math.Clamp(processorCount / 2, 2, 4);

        private static readonly FrameWorkerPool Pool = new(DefaultWorkerCount(Environment.ProcessorCount));

        static FrameWorkers()
        {
            AppDomain.CurrentDomain.DomainUnload += (_, _) => Pool.Dispose();
        }

        internal static Task<T> Run<T>(Func<T> work, CancellationToken cancel = default) => Pool.Run(work, cancel);
        internal static Task Run(Action work, CancellationToken cancel = default) => Pool.Run(work, cancel);
    }
}
