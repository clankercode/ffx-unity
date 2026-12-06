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
                    case 'W': Need(log, p, 4 + Line); r.Add(new AtelLogRecord(t, Word(log, p), 0, 0, 0, p + 4, Line, 0)); i = p + 4 + Line; break;
                    case 'I':
                    case 'E': Need(log, p, 4); r.Add(new AtelLogRecord(t, Word(log, p), 0, 0, 0, 0, 0, 0)); i = p + 4; break;
                    case 'N':
                    case 'F': Need(log, p, 16); r.Add(new AtelLogRecord(t, Word(log, p), Word(log, p + 4), Word(log, p + 8), Word(log, p + 12), 0, 0, 0)); i = p + 16; break;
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
    /// game ran, with the same seeds, and checks what the C# side does against what the game did. Lines are seeded
    /// from the record's <c>S</c> lines (before the first touch of each epoch), the external calls are checked
    /// (address, arguments) and answered from the record (their result, and the lines the game had written by the end
    /// of the call, which are the next epoch's seeds); the C# VM's writes in an epoch are compared with the record's
    /// <c>W</c> lines, its instructions with the <c>I</c> records and the call's result with <c>E</c>.
    /// <para>The memory is reset per top-level call: the record seeds every line a call touches, so nothing carries
    /// over, and a mismatch in one call never spoils the next (the shadow re-seeds by construction).</para>
    /// </summary>
    public sealed class AtelLogReplay : IAtelHost
    {
        private readonly AtelMemory _m = new();
        private readonly AtelMemory _final = new();
        private readonly AtelVm _vm;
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
        /// <summary>Top-level calls replayed (all logs).</summary>
        public long Calls { get; private set; }
        /// <summary>Calls whose replay matched throughout.</summary>
        public long Matched { get; private set; }
        /// <summary>Calls that mismatched (each one is a fresh seed for the next: a re-seed).</summary>
        public long Mismatched { get; private set; }
        public long Instructions { get; private set; }
        public long ExternalCalls { get; private set; }
        public long NativesReplayed { get; private set; }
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

        /// <summary>The last known bytes of every line the last <see cref="Replay"/> touched (the record's seeds, then the
        /// C# VM's writes, in order): the VM's view of the game at the update's end, where it ran.</summary>
        public AtelMemory Final => _final;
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
            _final.Clear();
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
            return LastMismatches.Count == 0;
        }

        // ---- one top-level call ----

        private sealed class Stop : Exception { }

        private void ReplayCall(AtelLogRecord start)
        {
            int end = _at + 1;
            while (end < _recs.Count && _recs[end].Tag != (byte)'E') end++;
            if (end >= _recs.Count) throw new FormatException("atel log: a call without its end");
            _m.Clear();
            _vm.ClearTrace();
            _at++;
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
            _at = end + 1;
            bool same = LastMismatches.Count == before;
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

        /// <summary>Reads the epoch's seeds: the <c>S</c> records up to the next external call.</summary>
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
                    _final.Load(_recs[i].A, new ReadOnlySpan<byte>(_log, _recs[i].Offset, AtelLog.Line));
                }
                else if (t != (byte)'I') break;
            }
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
            foreach (uint line in _dirty) _final.Load(line, _m.Line(line));
            foreach (uint line in _dirty)
            {
                LinesCompared++;
                var mine = _m.Line(line)!;
                if (!native.TryGetValue(line, out int off))
                {
                    Mismatch(AtelPaths.Name(_final, line), "written", "not written");
                    return;
                }
                for (int k = 0; k < AtelLog.Line; k++)
                    if (mine[k] != _log[off + k])
                    {
                        Mismatch(AtelPaths.Name(_final, line + (uint)k), Hex8(mine, k), Hex8(_log, off + k));
                        return;
                    }
            }
            foreach (uint line in native.Keys)
                if (_dirty.BinarySearch(line) < 0)
                {
                    LinesCompared++;
                    Mismatch(AtelPaths.Name(_final, line), "not written", "written");
                    return;
                }
        }

        /// <summary>The external call's effects: the next epoch's seeds come from the record (the lines as the game
        /// left them), so the C# memory starts the epoch over.</summary>
        private void AfterExternal()
        {
            _m.Clear();
            BeginEpoch();
        }

        private void CheckInstruction(uint w, uint pc, byte op, uint operand)
        {
            Instructions++;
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

        public void NativeFinish(uint id, uint w, uint args, uint stack)
        {
            Native('F', id, w, args, stack);
            NativesReplayed++;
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
