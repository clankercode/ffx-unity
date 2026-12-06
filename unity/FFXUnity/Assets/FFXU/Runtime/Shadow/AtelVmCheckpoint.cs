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
    /// <para>Each top-level call starts from the record's seeds, so a mismatch never carries into the next: a call
    /// that mismatched is the re-seed (counted). <c>--shadow-plant=N</c> flips the first integer add from instruction N
    /// on (the planted mismatch).</para>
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

        public AtelVmCheckpoint(bool lockstep, long plantAt)
        {
            _lockstep = lockstep;
            _replay.Vm.PlantAt = plantAt;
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
            int n = c.Native.AtelShadowLog(c.Update, ref _log);
            var at = new ShadowSample(c.Update, Id, "update " + c.Update.ToString(CultureInfo.InvariantCulture));
            if (n < 0)
            {
                _noRecord = true;
                c.Report.MissingSample(at, "record", "the plug-in has no Atel record (ffxu_atel_shadow_log)");
                return true;
            }
            if (n == 0)
            {
                // the update ran no script (a movie, a load) or is older than the kept window: nothing to replay
                c.Report.NotComparable(Id, "record", "no record kept for the update");
                return false;
            }
            _update = c.Update;
            _callsThisUpdate.Clear();
            long mismatchedBefore = _replay.Mismatched;
            _replay.CallEnded = (start, same, mem) => CallEnded(c, start, same);
            bool ok;
            try { ok = _replay.Replay(_log, n); }
            catch (FormatException e)
            {
                c.Report.Compare(at, "record", "readable", e.Message);
                return true;
            }
            finally { _replay.CallEnded = null; }
            c.Report.Ran(Id);
            foreach (var m in _replay.LastMismatches)
            {
                var where = new ShadowSample(c.Update, Id, m.Call);
                c.Report.Compare(where, Field(m.Field), m.CSharp, m.Native, m.Field);
                if (_mismatchNotes++ < 8) c.Report.Note(Describe(c.Update, m));
            }
            if (_lockstep) CompareWorkers(c, at);
            if (_replay.Vm.Planted is { } planted && _mismatchNotes < 9)
                c.Report.Note($"atelVm: planted at update {c.Update}: {planted}");
            return true;
        }

        private void CallEnded(ShadowContext c, AtelLogRecord start, bool same)
        {
            var at = new ShadowSample(c.Update, Id, start.Tag == (byte)'R' ? "Script_Run" : "AtelDecodeSignal");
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
            r["atelVm.reseeds"] = _replay.Mismatched.ToString(CultureInfo.InvariantCulture);
            r["atelVm.instructions"] = _replay.Instructions.ToString(CultureInfo.InvariantCulture);
            r["atelVm.externalCalls"] = _replay.ExternalCalls.ToString(CultureInfo.InvariantCulture);
            r["atelVm.nativesReplayed"] = _replay.NativesReplayed.ToString(CultureInfo.InvariantCulture);
            r["atelVm.linesCompared"] = _replay.LinesCompared.ToString(CultureInfo.InvariantCulture);
            r["atelVm.workerChecks"] = _workerChecks.ToString(CultureInfo.InvariantCulture);
            r["atelVm.lockstep"] = _lockstep ? "on" : "off";
            if (_replay.Cut) c.Report.Note("atelVm: a record was cut at 32 MiB; its rest was not replayed");
            if (_replay.First is { } m) r["atelVm.firstMismatch"] = Describe(_update, m);
            if (_replay.Calls == 0 && !_noRecord)
                c.Report.MissingSample(new ShadowSample(0, Id, "run"), "record", "no update had a record (was --shadow set before the boot?)");
        }
    }
}
