// FFXU (lane C2, atel-vm): replays the native game's Atel record through the C# VM and checks it, call by call.
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FFXU.Game.Atel.Vm
{
    /// <summary>One record of the native log (<c>native/include/ffx_unity_atel.h</c>, "Lane C2").</summary>
    public readonly struct AtelLogRecord
    {
        public readonly byte Tag;
        /// <summary>The words after the tag (as many as the tag has; <c>C</c>: address, then the call's words).</summary>
        public readonly uint A, B, C, D;
        /// <summary><c>C</c>: the words; <c>S</c>/<c>W</c>: the line's bytes (offset into the log).</summary>
        public readonly int Offset, Count;
        /// <summary><c>C</c>: <c>EAX</c>; <c>P</c>: the poll's result.</summary>
        public readonly uint Result;

        public AtelLogRecord(byte tag, uint a, uint b, uint c, uint d, int offset, int count, uint result)
        {
            Tag = tag; A = a; B = b; C = c; D = d; Offset = offset; Count = count; Result = result;
        }
    }

    /// <summary>Reads the native log's records.</summary>
    public static class AtelLog
    {
        public const int Line = AtelMemory.LineSize;

        /// <summary>The log's records; throws <see cref="FormatException"/> on a broken log.</summary>
        public static List<AtelLogRecord> Parse(ReadOnlySpan<byte> log)
        {
            static uint Word(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at, 4));
            var r = new List<AtelLogRecord>();
            int i = 0;
            while (i < log.Length)
            {
                byte t = log[i];
                int p = i + 1;
                switch ((char)t)
                {
                    case 'R': Need(log, p, 12); r.Add(new AtelLogRecord(t, Word(log, p), Word(log, p + 4), Word(log, p + 8), 0, 0, 0, 0)); i = p + 12; break;
                    case 'D': Need(log, p, 8); r.Add(new AtelLogRecord(t, Word(log, p), Word(log, p + 4), 0, 0, 0, 0, 0)); i = p + 8; break;
                    case 'S':
                    case 'W':
                    case 'A': Need(log, p, 4 + Line); r.Add(new AtelLogRecord(t, Word(log, p), 0, 0, 0, p + 4, Line, 0)); i = p + 4 + Line; break;
                    case 'I':
                    case 'E': Need(log, p, 4); r.Add(new AtelLogRecord(t, Word(log, p), 0, 0, 0, 0, 0, 0)); i = p + 4; break;
                    case 'N': Need(log, p, 20); r.Add(new AtelLogRecord(t, Word(log, p), Word(log, p + 4), Word(log, p + 8), Word(log, p + 12), 0, 0, Word(log, p + 16))); i = p + 20; break;
                    case 'F': Need(log, p, 21); r.Add(new AtelLogRecord(t, Word(log, p), Word(log, p + 4), Word(log, p + 8), Word(log, p + 12), 0, log[p + 16], Word(log, p + 17))); i = p + 21; break;
                    case 'P': Need(log, p, 13); r.Add(new AtelLogRecord(t, Word(log, p), Word(log, p + 4), Word(log, p + 8), 0, 0, 0, log[p + 12])); i = p + 13; break;
                    case 'C':
                    {
                        Need(log, p, 5);
                        int n = log[p + 4];
                        Need(log, p, 5 + 4 * n + 4);
                        r.Add(new AtelLogRecord(t, Word(log, p), 0, 0, 0, p + 5, n, Word(log, p + 5 + 4 * n)));
                        i = p + 5 + 4 * n + 4;
                        break;
                    }
                    case 'X': r.Add(new AtelLogRecord(t, 0, 0, 0, 0, 0, 0, 0)); i = p; break;
                    default: throw new FormatException($"atel log: unknown tag 0x{t:x2} at {i}");
                }
            }
            return r;
        }

        private static void Need(ReadOnlySpan<byte> log, int at, int n)
        {
            if (at + n > log.Length) throw new FormatException($"atel log: record at {at - 1} cut short");
        }
    }

    /// <summary>Where the C# VM and the record first differ.</summary>
    public sealed class AtelMismatch
    {
        /// <summary>A field path: <c>call</c>, <c>native.args</c>, <c>instruction</c>, <c>result</c>, or the state a written
        /// byte belongs to (<c>ctrl[0].worker[3].level[0].pc</c>, <see cref="AtelPaths"/>; hex when it has no name).</summary>
        public string Field = "";
        public string CSharp = "", Native = "";
        /// <summary>The top-level call it happened in (<c>Script_Run(w=..., mode=..)</c>).</summary>
        public string Call = "";
        /// <summary>The worker's last instructions before it (C#'s), oldest first.</summary>
        public AtelTraceEntry[] Trail = Array.Empty<AtelTraceEntry>();
        /// <summary>The worker (its address), 0 for a decode.</summary>
        public uint Worker;
        /// <summary>The record's arguments of the external call where it showed (empty for a line or the trace).</summary>
        public string Replay = "";

        public override string ToString() => $"{Field}: C# {CSharp}, native {Native} in {Call}";
    }

    /// <summary>
    /// Runs the native game's record through the C# VM: each top-level <c>Script_Run</c> and <c>AtelDecodeSignal</c> the
    /// game ran, and checks what the C# side does against what the game did: its instructions against the <c>I</c>
    /// records, its external calls (address, arguments) against <c>C</c>/<c>N</c>/<c>P</c>/<c>F</c>, the lines it
    /// wrote in each epoch against <c>W</c> and the call's result against <c>E</c>.
    /// <para>The C# memory is the VM's own and is kept across calls and updates. It takes from the record only what
    /// the interpreter does not make itself (<see cref="Taken"/>):</para>
    /// <list type="bullet">
    /// <item>bytes an external call changed: the <c>A</c> lines after the call (lines the interpreter wrote earlier
    /// in the run) and, in the epoch after it, the <c>S</c> bytes that differ from the C# memory;</item>
    /// <item>bytes changed outside the interpreter before the run first touched their line (the engine between runs,
    /// or an external call): the <c>S</c> bytes that differ;</item>
    /// <item>lines the VM has never held (script code, a block the engine loaded), whole;</item>
    /// <item>the results of external calls and native polls.</item>
    /// </list>
    /// <para>What the interpreter writes is never taken: it is compared. A byte both the interpreter and an external
    /// call wrote in one run is counted and reported (<see cref="Overlaps"/>), and the call's value is kept, since the
    /// game's next reads see it. With <see cref="Reseed"/> (a debug fallback) the memory is instead dropped at each
    /// call and after each external call and filled from the record's seeds, as the first draft did.</para>
    /// </summary>
    public sealed class AtelLogReplay : IAtelHost
    {
        private readonly AtelMemory _m = new();
        private readonly AtelVm _vm;
        /// <summary>Per line, the bytes the C# interpreter wrote in the current top-level call (bit k: byte k).</summary>
        private readonly Dictionary<uint, ulong> _runWritten = new();
        /// <summary>Lines the current top-level call has seen (seeded, written or changed by a call).</summary>
        private readonly HashSet<uint> _runSeen = new();
        private string _lastExternal = "";
        private byte[] _log = Array.Empty<byte>();
        private List<AtelLogRecord> _recs = new();
        private int _at;
        private readonly Dictionary<uint, int> _seeds = new();
        private readonly List<uint> _dirty = new();
        private string _call = "";
        private uint _worker;
        private AtelMismatch? _first;

        public AtelLogReplay()
        {
            _vm = new AtelVm(_m, this);
            _m.Fill = FillFromSeeds;
        }

        public AtelVm Vm => _vm;

        /// <summary>Debug fallback (<c>--shadow-reseed</c>): drop the memory at every call and after every external call
        /// and fill it from the record's seeds. Off by default: the VM keeps its own memory.</summary>
        public bool Reseed { get; set; }

        /// <summary>Re-seeds done (with <see cref="Reseed"/>): calls plus external calls.</summary>
        public long Reseeds { get; private set; }

        /// <summary>What the C# VM computed itself and what it took from the record, in bytes and fields.</summary>
        public sealed class Tally
        {
            /// <summary>Bytes the interpreter wrote and the record's <c>W</c> lines checked.</summary>
            public long ComputedBytes;
            /// <summary>Bytes taken because an external call (game function, native) changed them.</summary>
            public long CallBytes;
            /// <summary>Bytes taken because something outside the interpreter changed them before the run first touched
            /// the line: the engine between runs, or an external call of this run (the record cannot tell which).</summary>
            public long OutsideBytes;
            /// <summary>Bytes of lines the VM had never held, taken whole.</summary>
            public long NewBytes;
            /// <summary>Bytes taken after a mismatch: the lines the rest of that call recorded, so the VM's own wrong
            /// bytes do not carry into the next call.</summary>
            public long ResyncBytes;
            /// <summary>Results taken: <c>EAX</c> of game functions and native polls.</summary>
            public long ResultFields;
            /// <summary>Bytes an external call wrote over the interpreter's in the same run.</summary>
            public long OverlapBytes;
            /// <summary>Instructions checked (each opcode and operand the C# VM decoded itself).</summary>
            public long InstructionFields;
            /// <summary>External calls checked (address and arguments the C# VM computed itself).</summary>
            public long CallFields;

            public long TakenBytes => CallBytes + OutsideBytes + NewBytes + ResyncBytes;

            public void Add(Tally t)
            {
                ComputedBytes += t.ComputedBytes; CallBytes += t.CallBytes; OutsideBytes += t.OutsideBytes;
                NewBytes += t.NewBytes; ResyncBytes += t.ResyncBytes; ResultFields += t.ResultFields; OverlapBytes += t.OverlapBytes;
                InstructionFields += t.InstructionFields; CallFields += t.CallFields;
            }

            public void Reset() => this.ComputedBytes = this.CallBytes = this.OutsideBytes = this.NewBytes = this.ResyncBytes =
                this.ResultFields = this.OverlapBytes = this.InstructionFields = this.CallFields = 0;
        }

        /// <summary>The last <see cref="Replay"/>'s tally.</summary>
        public Tally Last { get; } = new();
        /// <summary>All replays'.</summary>
        public Tally Total { get; } = new();

        /// <summary>A byte both the interpreter and an external call wrote in one run.</summary>
        public readonly struct Overlap
        {
            public readonly string Field, Call, External;
            public readonly int Bytes;
            public Overlap(string field, string call, string external, int bytes)
            {
                Field = field; Call = call; External = external; Bytes = bytes;
            }

            public override string ToString() => $"{Field}: {Bytes} byte(s) written by the interpreter, then by {External}, in {Call}";
        }

        /// <summary>The last <see cref="Replay"/>'s overlaps (at most 16 kept).</summary>
        public List<Overlap> Overlaps { get; } = new();
        /// <summary>Top-level calls replayed (all logs).</summary>
        public long Calls { get; private set; }
        /// <summary>Calls whose replay matched throughout.</summary>
        public long Matched { get; private set; }
        /// <summary>Calls that mismatched (each one is a fresh seed for the next: a re-seed).</summary>
        public long Mismatched { get; private set; }
        public long Instructions { get; private set; }
        public long ExternalCalls { get; private set; }
        public long NativesReplayed { get; private set; }
        /// <summary>Per-opcode instruction counts (indexed by opcode <c>0x00..0x7a</c>).</summary>
        public readonly long[] OpcodeCounts = new long[AtelVm.Last + 1];
        /// <summary>Lines compared (written lines of every epoch).</summary>
        public long LinesCompared { get; private set; }
        /// <summary>Workers that ran (distinct per log).</summary>
        public int Workers { get; private set; }
        /// <summary>The record was cut (<c>X</c>) in a log.</summary>
        public bool Cut { get; private set; }
        /// <summary>The first mismatch since construction.</summary>
        public AtelMismatch? First => _first;
        /// <summary>Called when a top-level call's replay ends (its start record, whether it matched, the C# memory
        /// as the call left it): the shadow reads the worker's fields there.</summary>
        public Action<AtelLogRecord, bool, AtelMemory>? CallEnded { get; set; }

        /// <summary>The C# VM's memory as the last <see cref="Replay"/> left it: its view of the game at the update's end.</summary>
        public AtelMemory Final => _m;
        /// <summary>The workers (addresses) <c>Script_Run</c> ran for in the last <see cref="Replay"/>.</summary>
        public HashSet<uint> RanWorkers { get; } = new();

        /// <summary>The mismatches of the last <see cref="Replay"/>.</summary>
        public List<AtelMismatch> LastMismatches { get; } = new();

        /// <summary>Replays one update's record. Returns whether everything matched.</summary>
        public bool Replay(byte[] log, int length)
        {
            _log = log;
            _recs = AtelLog.Parse(new ReadOnlySpan<byte>(log, 0, length));
            _at = 0;
            LastMismatches.Clear();
            Overlaps.Clear();
            Last.Reset();
            RanWorkers.Clear();
            var workers = RanWorkers;
            while (_at < _recs.Count)
            {
                var r = _recs[_at];
                if (r.Tag == (byte)'X') { Cut = true; _at++; continue; }
                if (r.Tag != (byte)'R' && r.Tag != (byte)'D')
                    throw new FormatException($"atel log: record {_at} ({(char)r.Tag}) outside a call");
                if (r.Tag == (byte)'R') workers.Add(r.A);
                ReplayCall(r);
            }
            Workers = workers.Count;
            Total.Add(Last);
            return LastMismatches.Count == 0;
        }

        // ---- one top-level call ----

        private sealed class Stop : Exception { }

        private void ReplayCall(AtelLogRecord start)
        {
            int end = _at + 1;
            while (end < _recs.Count && _recs[end].Tag != (byte)'E') end++;
            if (end >= _recs.Count) throw new FormatException("atel log: a call without its end");
            int callAt = _at;
            if (Reseed) { _m.Clear(); Reseeds++; }
            _runWritten.Clear();
            _runSeen.Clear();
            _vm.ClearTrace();
            _at++;
            _lastExternal = "";
            BeginEpoch();
            Calls++;
            int before = LastMismatches.Count;
            uint result = 0;
            bool isRun = start.Tag == (byte)'R';
            _worker = isRun ? start.A : 0;
            _call = isRun
                ? $"Script_Run(w=0x{start.A:x8}, mode={start.B}, callbacks={start.C})"
                : $"AtelDecodeSignal(index={start.A}, level={unchecked((int)start.B)})";
            _vm.OnInstruction = CheckInstruction;
            try
            {
                if (isRun) result = _vm.ScriptRun(start.A, start.B, start.C);
                else _vm.DecodeSignal(start.A, unchecked((int)start.B));
                EndEpoch();
                if (Next().Tag != (byte)'E') Mismatch("end", "returned", Next().Tag == 0 ? "end of log" : $"'{(char)Next().Tag}'");
                else if (isRun && Next().A != result) Mismatch("result", Hex(result), Hex(Next().A));
            }
            catch (Stop) { }
            catch (MissingMemoryException e)
            {
                Mismatch("memory", $"read 0x{e.Address:x8}", "never touched it", noThrow: true);
            }
            catch (AtelFaultException e)
            {
                Mismatch("fault", e.Message, "no fault", noThrow: true);
            }
            finally { _vm.OnInstruction = null; }
            bool same = LastMismatches.Count == before;
            // a mismatch stopped the call: each line's last state in the record puts the VM's memory right
            if (!same && !Reseed)
            {
                var last = new Dictionary<uint, int>();
                for (int i = callAt + 1; i < end; i++)
                {
                    byte t = _recs[i].Tag;
                    if (t == (byte)'S' || t == (byte)'W' || t == (byte)'A') last[_recs[i].A] = _recs[i].Offset;
                }
                foreach (var kv in last) Take(kv.Key, kv.Value, Source.Resync);
                // lines the C# VM wrote that the game's call never touched: dropped, so they come back as new lines
                _dirty.Clear();
                foreach (uint line in _m.DirtyLines) if (!last.ContainsKey(line)) _dirty.Add(line);
                foreach (uint line in _dirty) _m.Forget(line, AtelLog.Line);
            }
            _at = end + 1;
            if (same) Matched++;
            else Mismatched++;
            CallEnded?.Invoke(start, same, _m);
        }

        private AtelLogRecord Next() => _at < _recs.Count ? _recs[_at] : default;

        private void Mismatch(string field, string csharp, string native, string replay = "", bool noThrow = false)
        {
            var m = new AtelMismatch
            {
                Field = field, CSharp = csharp, Native = native, Call = _call, Worker = _worker,
                Trail = _worker != 0 ? _vm.LastInstructions(_worker) : Array.Empty<AtelTraceEntry>(),
                Replay = replay,
            };
            LastMismatches.Add(m);
            _first ??= m;
            if (!noThrow) throw new Stop();
        }

        // ---- epochs ----

        /// <summary>Reads the epoch's seeds (the <c>S</c> records up to the next external call): a line the VM has never
        /// held is taken whole; of a held line only the bytes that differ, which an external call of this run changed
        /// (the run saw the line before) or something outside the interpreter did before the run's first touch.</summary>
        private void BeginEpoch()
        {
            _seeds.Clear();
            _m.ClearDirty();
            for (int i = _at; i < _recs.Count; i++)
            {
                byte t = _recs[i].Tag;
                if (t == (byte)'S')
                {
                    _seeds[_recs[i].A] = _recs[i].Offset;
                    // a line the run saw before and that differs now: the external call between changed it; a line
                    // the run touches for the first time: something outside the interpreter changed it before (the
                    // engine between runs, or an external call of this run)
                    uint line = _recs[i].A;
                    if (!Reseed) Take(line, _recs[i].Offset, _runSeen.Contains(line) ? Source.Call : Source.Outside);
                    _runSeen.Add(line);
                }
                else if (t != (byte)'I') break;
            }
        }

        private enum Source { Outside, Call, Resync }

        /// <summary>Brings the C# memory's line to the record's bytes at <paramref name="off"/>, counting what it took.</summary>
        private void Take(uint line, int off, Source from)
        {
            var mine = _m.Line(line);
            var theirs = new ReadOnlySpan<byte>(_log, off, AtelLog.Line);
            if (mine == null)
            {
                _m.Load(line, theirs);
                Last.NewBytes += AtelLog.Line;
                return;
            }
            ulong differ = 0;
            for (int k = 0; k < AtelLog.Line; k++)
                if (mine[k] != theirs[k]) differ |= 1UL << k;
            if (differ == 0) return;
            int n = PopCount(differ);
            if (from == Source.Resync) Last.ResyncBytes += n;
            else if (from == Source.Outside) Last.OutsideBytes += n;
            else Last.CallBytes += n;
            if (from == Source.Call && _runWritten.TryGetValue(line, out ulong ours) && (ours & differ) != 0)
            {
                int both = PopCount(ours & differ);
                Last.OverlapBytes += both;
                if (Overlaps.Count < 16)
                    Overlaps.Add(new Overlap(AtelPaths.Name(_m, line + (uint)TrailingZeros(ours & differ)), _call, _lastExternal, both));
            }
            theirs.CopyTo(mine);
        }

        /// <summary>The <c>A</c> records after an external call: lines the interpreter wrote this run that the call changed.</summary>
        private void TakeAfter()
        {
            while (_at < _recs.Count && _recs[_at].Tag == (byte)'A')
            {
                if (!Reseed) Take(_recs[_at].A, _recs[_at].Offset, Source.Call);
                _at++;
            }
        }

        private static int PopCount(ulong v)
        {
            int n = 0;
            while (v != 0) { v &= v - 1; n++; }
            return n;
        }

        private static int TrailingZeros(ulong v)
        {
            int n = 0;
            while (v != 0 && (v & 1) == 0) { v >>= 1; n++; }
            return n;
        }

        private bool FillFromSeeds(uint line, byte[] into)
        {
            if (!_seeds.TryGetValue(line, out int off)) return false;
            Array.Copy(_log, off, into, 0, AtelLog.Line);
            return true;
        }

        /// <summary>The epoch ends: skip its seeds and trace (already used), compare its written lines.</summary>
        private void EndEpoch()
        {
            while (_at < _recs.Count && (_recs[_at].Tag == (byte)'S' || _recs[_at].Tag == (byte)'I'))
            {
                if (_recs[_at].Tag == (byte)'I') Mismatch("instruction", "none", Insn(_recs[_at].A));
                _at++;
            }
            var native = new Dictionary<uint, int>();
            while (_at < _recs.Count && _recs[_at].Tag == (byte)'W')
            {
                native[_recs[_at].A] = _recs[_at].Offset;
                _at++;
            }
            _dirty.Clear();
            _dirty.AddRange(_m.DirtyLines);
            _dirty.Sort();
            foreach (uint line in _dirty)
            {
                _runSeen.Add(line);
                ulong wrote = _m.WrittenMask(line);
                _runWritten[line] = (_runWritten.TryGetValue(line, out ulong had) ? had : 0) | wrote;
            }
            foreach (uint line in _dirty)
            {
                LinesCompared++;
                Last.ComputedBytes += PopCount(_m.WrittenMask(line));
                var mine = _m.Line(line)!;
                if (!native.TryGetValue(line, out int off))
                {
                    Mismatch(AtelPaths.Name(_m, line), "written", "not written");
                    return;
                }
                for (int k = 0; k < AtelLog.Line; k++)
                    if (mine[k] != _log[off + k])
                    {
                        Mismatch(AtelPaths.Name(_m, line + (uint)k), Hex8(mine, k), Hex8(_log, off + k));
                        return;
                    }
            }
            foreach (uint line in native.Keys)
                if (_dirty.BinarySearch(line) < 0)
                {
                    LinesCompared++;
                    Mismatch(AtelPaths.Name(_m, line), "not written", "written");
                    return;
                }
        }

        /// <summary>The external call's effects: the lines it changed that the interpreter wrote this run (<c>A</c>), then
        /// the next epoch's seeds. With <see cref="Reseed"/> the C# memory starts the epoch over from the seeds.</summary>
        private void AfterExternal()
        {
            TakeAfter();
            if (Reseed) { _m.Clear(); Reseeds++; }
            BeginEpoch();
        }

        private void CheckInstruction(uint w, uint pc, byte op, uint operand)
        {
            Instructions++;
            Last.InstructionFields++;
            if (op <= AtelVm.Last) OpcodeCounts[op]++;
            while (_at < _recs.Count && _recs[_at].Tag == (byte)'S') _at++;
            var r = Next();
            uint mine = ((uint)op << 24) | (operand & 0x00ffffff);
            if (r.Tag != (byte)'I') Mismatch("instruction", Insn(mine), r.Tag == 0 ? "end of log" : $"'{(char)r.Tag}'");
            if (r.A != mine) Mismatch("instruction", Insn(mine), Insn(r.A));
            _at++;
        }

        // ---- the host ----

        public uint Call(uint addr, int count, uint a0 = 0, uint a1 = 0, uint a2 = 0, uint a3 = 0)
        {
            EndEpoch();
            ExternalCalls++;
            var r = Next();
            uint[] mine = { a0, a1, a2, a3 };
            string mineText = CallText(addr, count, mine);
            if (r.Tag != (byte)'C') Mismatch("call", mineText, $"'{(char)r.Tag}'");
            string native = CallText(r.A, r.Count, LogWords(r));
            if (!string.Equals(mineText, native, StringComparison.Ordinal)) Mismatch("call", mineText, native, native);
            Last.CallFields++;
            Last.ResultFields++;
            _lastExternal = native;
            _at++;
            AfterExternal();
            return r.Result;
        }

        public void NativeStart(uint id, uint w, uint args, uint stack) => Native('N', id, w, args, stack);

        public byte NativePoll(uint id, uint w, uint args)
        {
            var r = Native('P', id, w, args, 0);
            return (byte)r.Result;
        }

        public (NativeResultKind Kind, uint Value) NativeFinish(uint id, uint w, uint args, uint stack)
        {
            var r = Native('F', id, w, args, stack);
            NativesReplayed++;
            Last.ResultFields++;
            return ((NativeResultKind)r.Count, r.Result);
        }

        private AtelLogRecord Native(char tag, uint id, uint w, uint args, uint stack)
        {
            EndEpoch();
            ExternalCalls++;
            var r = Next();
            string mine = NativeText(tag, id, w, args, stack);
            if (r.Tag != (byte)tag) Mismatch("native", mine, r.Tag == 0 ? "end of log" : $"'{(char)r.Tag}'");
            string native = NativeText((char)r.Tag, r.A, r.B, r.C, tag == 'P' ? 0 : r.D);
            if (!string.Equals(mine, native, StringComparison.Ordinal)) Mismatch("native.args", mine, native, native);
            Last.CallFields++;
            if (tag == 'P') Last.ResultFields++;
            _lastExternal = native;
            _at++;
            AfterExternal();
            return r;
        }

        // ---- text ----

        private uint[] LogWords(AtelLogRecord r)
        {
            var w = new uint[r.Count];
            for (int i = 0; i < r.Count; i++) w[i] = BinaryPrimitives.ReadUInt32LittleEndian(_log.AsSpan(r.Offset + 4 * i, 4));
            return w;
        }

        private static string CallText(uint addr, int count, uint[] words)
        {
            var sb = new StringBuilder();
            sb.Append("0x").Append(addr.ToString("x8", CultureInfo.InvariantCulture)).Append('(');
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("0x").Append((i < words.Length ? words[i] : 0).ToString("x", CultureInfo.InvariantCulture));
            }
            return sb.Append(')').ToString();
        }

        private static string NativeText(char tag, uint id, uint w, uint args, uint stack)
        {
            string what = tag switch { 'N' => "start", 'P' => "poll", _ => "finish" };
            return tag == 'P'
                ? $"{what} 0x{id:x4}(w=0x{w:x8}, args=0x{args:x8})"
                : $"{what} 0x{id:x4}(w=0x{w:x8}, args=0x{args:x8}, stack=0x{stack:x8})";
        }

        private static string Insn(uint insn) => $"{insn >> 24:x2}" + ((insn & 0xffffff) != 0 ? $" {insn & 0xffffff:x4}" : "");
        private static string Hex(uint v) => "0x" + v.ToString("x", CultureInfo.InvariantCulture);

        private static string Hex8(byte[] b, int at)
        {
            var sb = new StringBuilder();
            for (int i = at; i < Math.Min(at + 8, b.Length); i++) sb.Append(b[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }
}
