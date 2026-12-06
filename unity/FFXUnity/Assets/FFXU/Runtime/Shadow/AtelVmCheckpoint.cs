// FFXU (lane C2, atel-vm): the C# Atel VM run beside the native game, call by call, and its workers against B68's.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Game.Atel.Vm;
using FFXU.Runtime.DebugTools;

namespace FFXU.Shadow
{
    /// <summary>
    /// <c>atelVm</c>: for each update the harness sees, takes the native game's record of its Atel interpreter for
    /// that update (<c>ffxu_atel_shadow_log</c>) and replays it through the C# VM (<see cref="AtelLogReplay"/>): every
    /// top-level <c>Script_Run</c> and <c>AtelDecodeSignal</c> with the game's seeds, checking each instruction, each
    /// external call (game functions and natives, with their arguments) and every line the call wrote. The call's
    /// result and its written lines are compared as fields; the first mismatch keeps its path
    /// (<c>atelVm.ctrl[0].worker[3].level[0].pc</c>), the worker's last 16 instructions and the record's arguments.
    /// <para>Under <c>--shadow-lockstep</c> the game is held at every boundary until the update is checked; then, for
    /// each worker that ran, its entry, level, wait state, PC offset and stack depth as the C# VM left them are
    /// compared with B68's live sample (<c>ATLW</c>) of the same boundary.</para>
    /// <para>The C# VM keeps its own memory across calls and updates and takes from the record only what external
    /// calls and the engine changed (<see cref="AtelLogReplay"/>); the run totals say how many bytes it computed itself
    /// and how many it took, per update. <c>--shadow-reseed</c> (debug only) re-seeds at every call and external call
    /// instead. <c>--shadow-plant=N</c> flips the first integer result (arithmetic, logic, compare) from instruction N on (the planted mismatch, in a
    /// value the interpreter computes).</para>
    /// </summary>
    public sealed class AtelVmCheckpoint : IShadowCheckpoint
    {
        public const string Id = "atelVm";

        private readonly AtelLogReplay _replay = new();
        private byte[] _log = new byte[1 << 16];
        private byte[] _atlw = new byte[4096];
        private readonly List<AtelLiveWorker> _live = new();
        private readonly bool _lockstep;
        private bool _noRecord;
        private uint _update;
        private readonly Dictionary<uint, (string Call, uint Result)> _callsThisUpdate = new();
        private long _mismatchNotes;
        private long _workerChecks;
        /// <summary>The update of the run's first mismatch (-1: none yet), for <c>atelVm.firstMismatch</c>.</summary>
        private long _firstMismatchUpdate = -1;
        private bool _plantNoted;

        private long _updates;
        private long _overlapNotes;
        /// <summary>The last update replayed (-1: none yet); the updates between it and the one observed are replayed
        /// too, while the native side still keeps their records.</summary>
        private long _lastReplayed = -1;
        private long _missedUpdates;
        /// <summary>How many updates' records the native side keeps (<c>atel_shadow.rs</c>'s <c>KEEP</c>).</summary>
        public const int Kept = 8;

        public AtelVmCheckpoint(bool lockstep, long plantAt, bool reseed = false)
        {
            _lockstep = lockstep;
            _replay.Vm.PlantAt = plantAt;
            _replay.Reseed = reseed;
        }

        public string Name => Id;
        public AtelLogReplay Replay => _replay;

        public bool Observe(ShadowContext c)
        {
            if (_noRecord) return false;
            if (c.Native == null)
            {
                _noRecord = true;
                c.Report.MissingSample(new ShadowSample(c.Update, Id, "record"), "record", "no native game");
                return true;
            }
            var at = new ShadowSample(c.Update, Id, "update " + c.Update.ToString(CultureInfo.InvariantCulture));
            // every update since the last one replayed, oldest first (a run without lockstep skips frames)
            long from = c.Update;
            if (_lastReplayed >= 0 && c.Update > _lastReplayed)
            {
                from = Math.Max(_lastReplayed + 1, (long)c.Update - (Kept - 1));
                _missedUpdates += from - (_lastReplayed + 1);
            }
            bool any = false;
            for (long u = from; u <= c.Update; u++)
            {
                int r = ReplayUpdate(c, (uint)u);
                if (r < 0) return true;
                any |= r > 0;
                if (!_plantNoted && _replay.Vm.Planted is { } planted)
                {
                    // once, with the update whose replay ran the planted instruction
                    _plantNoted = true;
                    c.Report.Note($"atelVm: planted at update {u}: {planted}");
                }
            }
            _lastReplayed = c.Update;
            if (!any)
            {
                // the update ran no script (a movie, a load) or is older than the kept window: nothing to replay
                c.Report.NotComparable(Id, "record", "no record kept for the update");
                return false;
            }
            if (_lockstep) CompareWorkers(c, at);
            return true;
        }

        /// <summary>Replays update <paramref name="update"/>'s record: 1 replayed, 0 none kept, -1 the plug-in has no
        /// record at all (reported).</summary>
        private int ReplayUpdate(ShadowContext c, uint update)
        {
            int n = c.Native!.AtelShadowLog(update, ref _log);
            var at = new ShadowSample(update, Id, "update " + update.ToString(CultureInfo.InvariantCulture));
            if (n < 0)
            {
                _noRecord = true;
                c.Report.MissingSample(at, "record", "the plug-in has no Atel record (ffxu_atel_shadow_log)");
                return -1;
            }
            if (n == 0) return 0;
            _update = update;
            _callsThisUpdate.Clear();
            _replay.CallEnded = (start, same, mem) => CallEnded(c, update, start, same);
            try { _replay.Replay(_log, n); }
            catch (FormatException e)
            {
                c.Report.Compare(at, "record", "readable", e.Message);
                return 1;
            }
            finally { _replay.CallEnded = null; }
            c.Report.Ran(Id);
            _updates++;
            foreach (var o in _replay.Overlaps)
                if (_overlapNotes++ < 8) c.Report.Note($"atelVm: overlap at update {update}: {o}");
            foreach (var m in _replay.LastMismatches)
            {
                if (_firstMismatchUpdate < 0) _firstMismatchUpdate = update;
                var where = new ShadowSample(update, Id, m.Call);
                c.Report.Compare(where, Field(m.Field), m.CSharp, m.Native, m.Field);
                if (_mismatchNotes++ < 8) c.Report.Note(Describe(update, m));
            }
            return 1;
        }

        private void CallEnded(ShadowContext c, uint update, AtelLogRecord start, bool same)
        {
            var at = new ShadowSample(update, Id, start.Tag == (byte)'R' ? "Script_Run" : "AtelDecodeSignal");
            // one check per call: it replayed to its end with every instruction, call and line the same
            if (same) c.Report.Compare(at, "call", "same", "same");
        }

        /// <summary>A mismatch's field kind: the path without its indices (<c>ctrl.worker.level.pc</c>).</summary>
        public static string Field(string path)
        {
            var sb = new StringBuilder();
            bool skip = false;
            foreach (char ch in path)
            {
                if (ch == '[') { skip = true; continue; }
                if (ch == ']') { skip = false; continue; }
                if (!skip) sb.Append(ch);
            }
            string f = sb.ToString();
            return f.StartsWith("0x", StringComparison.Ordinal) ? "memory" : f;
        }

        public static string Describe(uint update, AtelMismatch m)
        {
            var sb = new StringBuilder();
            sb.Append("atelVm: first mismatch at update ").Append(update).Append(" in ").Append(m.Call).Append(": ")
                .Append(m.Field).Append(" C# ").Append(m.CSharp).Append(", native ").Append(m.Native);
            if (m.Replay.Length > 0) sb.Append("; the record's call: ").Append(m.Replay);
            if (m.Trail.Length > 0)
            {
                sb.Append("; last instructions:");
                foreach (var e in m.Trail) sb.Append(' ').Append(e);
            }
            return sb.ToString();
        }

        /// <summary>The workers that ran this update, as the C# VM left them, against B68's live sample.</summary>
        private void CompareWorkers(ShadowContext c, in ShadowSample at)
        {
            if (_replay.RanWorkers.Count == 0) return;
            int n = c.Native!.AtelWorkers(ref _atlw);
            if (n <= 0 || !AtelWorkersCodec.Decode(_atlw, n, _live, out _))
            {
                c.Report.MissingSample(at, "workers", "no ATLW sample");
                return;
            }
            var mem = _replay.Final;
            foreach (var lw in _live)
            {
                if (!_replay.RanWorkers.Contains(lw.Address)) continue;
                string path = $"ctrl[{lw.Controller}].worker[{lw.Index}]";
                var where = new ShadowSample(c.Update, Id, path);
                if (!TryRead(mem, lw.Address, out byte level, out ushort entry, out byte wait, out uint pc, out int depth))
                {
                    c.Report.MissingSample(where, "worker", "the C# VM never read this worker's level", path);
                    continue;
                }
                _workerChecks++;
                c.Report.Compare(where, "worker.entry", entry, lw.Entry, path + ".entry");
                c.Report.Compare(where, "worker.level", level, lw.Level, path + ".level");
                c.Report.Compare(where, "worker.wait", wait, lw.Wait, path + $".level[{level}].wait");
                c.Report.Compare(where, "worker.pc", "0x" + pc.ToString("x8", CultureInfo.InvariantCulture),
                    "0x" + lw.Pc.ToString("x8", CultureInfo.InvariantCulture), path + $".level[{level}].pc");
                if (depth >= 0) c.Report.NotComparable(Id, "worker.stackDepth", "ATLW has no stack depth; the record's lines check it");
            }
        }

        private static bool TryRead(AtelMemory m, uint w, out byte level, out ushort entry, out byte wait, out uint pc, out int depth)
        {
            level = 0; entry = 0; wait = 0; pc = 0; depth = -1;
            try
            {
                if (!m.Has(w + WorkerLayout.Level) || !m.Has(w + WorkerLayout.Header)) return false;
                level = m.U8(w + WorkerLayout.Level);
                entry = m.U16(w + WorkerLayout.Entry);
                uint header = m.U32(w + WorkerLayout.Header);
                if (!m.Has(header)) return false;
                byte kind = m.U8(header);
                uint l = w + WorkerLayout.Levels + AtelVm.LevelIndex(kind, level) * LevelLayout.Size;
                if (!m.Has(l + LevelLayout.Pc) || !m.Has(l + LevelLayout.State)) return false;
                wait = m.U8(l + LevelLayout.State);
                pc = m.U32(l + LevelLayout.Pc);
                if (m.Has(w + WorkerLayout.Stack)) depth = m.I32(w + WorkerLayout.Stack);
                return true;
            }
            catch (MissingMemoryException) { return false; }
        }

        public void Finish(ShadowContext c)
        {
            var r = c.Report.Run;
            r["atelVm.calls"] = _replay.Calls.ToString(CultureInfo.InvariantCulture);
            r["atelVm.callsMatched"] = _replay.Matched.ToString(CultureInfo.InvariantCulture);
            r["atelVm.callsMismatched"] = _replay.Mismatched.ToString(CultureInfo.InvariantCulture);
            r["atelVm.reseed"] = _replay.Reseed ? "on (debug)" : "off";
            r["atelVm.reseeds"] = _replay.Reseeds.ToString(CultureInfo.InvariantCulture);
            var t = _replay.Total;
            string I(long v) => v.ToString(CultureInfo.InvariantCulture);
            string P(long v) => _updates == 0 ? "0" : ((double)v / _updates).ToString("0.#", CultureInfo.InvariantCulture);
            r["atelVm.updates"] = I(_updates);
            r["atelVm.updatesMissed"] = I(_missedUpdates);
            r["atelVm.computedBytes"] = I(t.ComputedBytes);
            r["atelVm.takenBytes"] = I(t.TakenBytes);
            r["atelVm.takenBytes.call"] = I(t.CallBytes);
            r["atelVm.takenBytes.outside"] = I(t.OutsideBytes);
            r["atelVm.takenBytes.new"] = I(t.NewBytes);
            r["atelVm.takenBytes.resync"] = I(t.ResyncBytes);
            r["atelVm.takenResults"] = I(t.ResultFields);
            r["atelVm.overlapBytes"] = I(t.OverlapBytes);
            r["atelVm.checkedInstructions"] = I(t.InstructionFields);
            r["atelVm.checkedCalls"] = I(t.CallFields);
            r["atelVm.perUpdate"] =
                $"computed {P(t.ComputedBytes)} B + {P(t.InstructionFields)} instructions + {P(t.CallFields)} call args; " +
                $"taken {P(t.CallBytes)} B from calls, {P(t.OutsideBytes)} B changed outside before first touch, {P(t.NewBytes)} B new lines, " +
                $"{P(t.ResultFields)} results; overlaps {P(t.OverlapBytes)} B";
            r["atelVm.instructions"] = _replay.Instructions.ToString(CultureInfo.InvariantCulture);
            var ops = new StringBuilder();
            for (int op = 0; op < _replay.OpcodeCounts.Length; op++)
            {
                if (_replay.OpcodeCounts[op] == 0) continue;
                if (ops.Length > 0) ops.Append(',');
                ops.Append(op.ToString("x2", CultureInfo.InvariantCulture));
            }
            r["atelVm.opcodesSeen"] = ops.ToString();
            r["atelVm.externalCalls"] = _replay.ExternalCalls.ToString(CultureInfo.InvariantCulture);
            r["atelVm.nativesReplayed"] = _replay.NativesReplayed.ToString(CultureInfo.InvariantCulture);
            r["atelVm.linesCompared"] = _replay.LinesCompared.ToString(CultureInfo.InvariantCulture);
            r["atelVm.workerChecks"] = _workerChecks.ToString(CultureInfo.InvariantCulture);
            r["atelVm.lockstep"] = _lockstep ? "on" : "off";
            if (_replay.Cut) c.Report.Note("atelVm: a record was cut at 32 MiB; its rest was not replayed");
            if (_replay.First is { } m)
                r["atelVm.firstMismatch"] = Describe(_firstMismatchUpdate >= 0 ? (uint)_firstMismatchUpdate : _update, m);
            if (_replay.Calls == 0 && !_noRecord)
                c.Report.MissingSample(new ShadowSample(0, Id, "run"), "record", "no update had a record (was --shadow set before the boot?)");
        }
    }
}
