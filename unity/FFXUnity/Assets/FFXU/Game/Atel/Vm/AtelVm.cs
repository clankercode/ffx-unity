// FFXU (lane C2, atel-vm): the Atel interpreter (Script_Run) and its signals, in C#.
// The logic follows ffx-rust's `ffx-script` crate: `src/vm/bridge/run.rs` (Script_Run and every opcode handler),
// `src/vm/bridge/signal.rs` (the signal queue, requests, starts and returns), `src/vm/bridge.rs` (worker lookup, the
// stack and the variable accessors) and `docs/formats/script.md`, MIT OR Apache-2.0 (see THIRD-PARTY-NOTICES.md).
// Every memory access and every call outside the interpreter happens in the same order as there, so a log of the
// native game's calls lines up with this one's.
#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Game.Atel.Vm
{
    /// <summary>One instruction the VM ran, for a mismatch report's last-16 trail.</summary>
    public readonly struct AtelTraceEntry
    {
        public readonly uint Pc;
        public readonly byte Opcode;
        public readonly uint Operand;
        public AtelTraceEntry(uint pc, byte opcode, uint operand) { Pc = pc; Opcode = opcode; Operand = operand; }
        public override string ToString() => $"{Pc:x8}:{Opcode:x2}" + (Operand != 0 ? $" {Operand:x4}" : "");
    }

    /// <summary>
    /// The Atel VM: <c>Script_Run</c> over its own memory (<see cref="AtelMemory"/>), the worker's current level run
    /// until it waits, ends or empties its stack; and <c>AtelDecodeSignal</c>, which starts queued requests. Natives
    /// and the game functions the interpreter calls go through <see cref="IAtelHost"/>.
    /// </summary>
    public sealed class AtelVm
    {
        /// <summary>Opcode with the largest number <c>Script_Run</c> dispatches.</summary>
        public const byte Last = 0x7a;
        public const int TraceLength = 16;

        public AtelMemory M { get; }
        public IAtelHost Host { get; set; }

        /// <summary>Instructions run since construction.</summary>
        public long Instructions { get; private set; }
        /// <summary>Natives completed (their result pushed).</summary>
        public long NativesFinished { get; private set; }

        /// <summary>Debug-only planted mismatch: when not negative, the first integer result computed from two operands
        /// (logic, arithmetic, integer compare, bit test) run as instruction number <see cref="PlantAt"/> or later gets
        /// its bit 0 flipped, once.</summary>
        public long PlantAt { get; set; } = -1;
        /// <summary>Where the plant fired (worker, PC, the right and the flipped value), or null.</summary>
        public string? Planted { get; private set; }

        /// <summary>Called before each instruction runs (worker, PC, opcode, operand): the replay checks it there.</summary>
        public Action<uint, uint, byte, uint>? OnInstruction { get; set; }

        private readonly Dictionary<uint, AtelTraceEntry[]> _trace = new();
        private readonly Dictionary<uint, int> _traceAt = new();

        public AtelVm(AtelMemory memory, IAtelHost host)
        {
            M = memory;
            Host = host;
        }

        // ---- the trail ----

        private void Trace(uint w, uint pc, byte op, uint operand)
        {
            if (!_trace.TryGetValue(w, out var ring))
            {
                _trace[w] = ring = new AtelTraceEntry[TraceLength];
                _traceAt[w] = 0;
            }
            int i = _traceAt[w];
            ring[i % TraceLength] = new AtelTraceEntry(pc, op, operand);
            _traceAt[w] = i + 1;
        }

        /// <summary>The last instructions worker <paramref name="w"/> (its address) ran, oldest first.</summary>
        public AtelTraceEntry[] LastInstructions(uint w)
        {
            if (!_trace.TryGetValue(w, out var ring)) return Array.Empty<AtelTraceEntry>();
            int n = _traceAt[w];
            int count = Math.Min(n, TraceLength);
            var r = new AtelTraceEntry[count];
            for (int k = 0; k < count; k++) r[k] = ring[(n - count + k) % TraceLength];
            return r;
        }

        /// <summary>Drops the trails (a re-seed).</summary>
        public void ClearTrace()
        {
            _trace.Clear();
            _traceAt.Clear();
        }

        // ---- globals, workers and levels ----

        private uint Ctx => M.U32(AtelGlobals.Context);
        private void SetError(uint v) => M.W32(AtelGlobals.Error, v);

        public static bool IsSmall(byte kind) => unchecked((byte)(kind - 5)) < 2;

        public static uint LevelIndex(byte kind, int level)
        {
            int l = Math.Max(level, 0);
            int max = IsSmall(kind) ? 1 : 8;
            return (uint)Math.Min(l, max);
        }

        /// <summary>Where worker <paramref name="index"/> starts from the first worker (<c>AtelGetBasicWork</c>'s
        /// layout: five size classes), computed with the original's wrapping 32-bit arithmetic.</summary>
        public static uint WorkerOffset(int index, ushort actors, ushort c5b8, ushort c558, ushort c2e8)
        {
            unchecked
            {
                int third = c5b8, second = c558, fourth = c2e8;
                int full = actors - second - fourth - third;
                if (index < full) return (uint)index * 0xb58;
                uint off = (uint)full * 0xb58;
                int rest = index - full;
                if (rest < second) return off + (uint)rest * 0x558;
                rest -= second;
                off += (uint)second * 0x558;
                if (rest < third) return off + (uint)rest * 0x5b8;
                rest -= third;
                off += (uint)third * 0x5b8;
                if (rest < fourth) return off + (uint)rest * 0x2e8;
                return off + (uint)fourth * 0x2b8 + (uint)rest * 0x30;
            }
        }

        public byte WorkerType(uint w) => M.U8(M.U32(w + WorkerLayout.Header));

        /// <summary><c>Script_WorkerLevel(worker, level)</c>.</summary>
        public uint WorkerLevel(uint w, int level) =>
            w + WorkerLayout.Levels + LevelIndex(WorkerType(w), level) * LevelLayout.Size;

        /// <summary><c>AtelGetBasicWork(index)</c>: worker <paramref name="index"/> of the current ctrl work, with
        /// the original's one-entry cache (in game memory).</summary>
        public uint BasicWork(int index) => BasicWorkIn(Ctx, index);

        public uint BasicWorkIn(uint c, int index)
        {
            ushort id = M.U16(c + CtrlLayout.Id);
            uint cached = M.U32(AtelGlobals.CacheWork);
            if (cached != 0 && id == unchecked((short)M.U16(AtelGlobals.CacheCtrl))
                && index == unchecked((short)M.U16(AtelGlobals.CacheIndex)))
                return cached;
            M.W16(AtelGlobals.CacheCtrl, id);
            M.W16(AtelGlobals.CacheIndex, unchecked((ushort)index));
            int i = index;
            if (i < 0)
            {
                i = 0;
                SetError(0);
            }
            if (i >= M.U16(c + CtrlLayout.Workers))
            {
                i = 0;
                SetError((M.U32(AtelGlobals.Error) + 1) & 0xff);
            }
            uint w = unchecked(M.U32(c + CtrlLayout.Work) + WorkerOffset(i, M.U16(c + CtrlLayout.Actors),
                M.U16(c + CtrlLayout.Class5b8), M.U16(c + CtrlLayout.Class558), M.U16(c + CtrlLayout.Class2e8)));
            M.W32(AtelGlobals.CacheWork, w);
            return w;
        }

        private uint Code(uint w)
        {
            uint b = M.U32(w + WorkerLayout.Block);
            return unchecked(M.U32(b + BlockLayout.Code) + b);
        }

        // ---- the stack ----

        private void Push(uint s, byte kind, uint value)
        {
            int d = M.I32(s + StackLayout.Depth);
            if (d >= StackLayout.Slots)
            {
                SetError(0);
                return;
            }
            M.W8(unchecked(s + StackLayout.Kinds + (uint)d), kind);
            M.W32(unchecked(s + StackLayout.Values + (uint)(d * 4)), value);
            M.W32(s + StackLayout.Depth, unchecked((uint)(d + 1)));
        }

        public void PushInt(uint s, uint v) => Push(s, StackLayout.Int, v);
        public void PushFloat(uint s, uint bits) => Push(s, StackLayout.Float, bits);

        private bool Top(uint s, out byte kind, out uint raw, out int depth)
        {
            int d = M.I32(s + StackLayout.Depth);
            if (d <= 0)
            {
                SetError(0);
                kind = 0; raw = 0; depth = 0;
                return false;
            }
            depth = d - 1;
            kind = M.U8(unchecked(s + StackLayout.Kinds + (uint)depth));
            raw = M.U32(unchecked(s + StackLayout.Values + (uint)(depth * 4)));
            return true;
        }

        /// <summary><c>Script_TopInt(worker, pop, stack)</c>.</summary>
        public uint TopInt(uint s, bool pop)
        {
            if (!Top(s, out byte kind, out uint raw, out int d)) return 0;
            uint v = X87.SlotInt(kind, raw);
            if (pop) M.W32(s + StackLayout.Depth, unchecked((uint)d));
            return v;
        }

        public uint PopInt(uint s) => TopInt(s, true);

        public uint PopFloat(uint s)
        {
            if (!Top(s, out byte kind, out uint raw, out int d)) return 0;
            M.W32(s + StackLayout.Depth, unchecked((uint)d));
            return X87.SlotFloat(kind, raw);
        }

        private bool TopTwoInts(uint s)
        {
            int d = M.I32(s + StackLayout.Depth);
            uint kinds = unchecked(s + StackLayout.Kinds + (uint)d);
            byte top = M.U8(unchecked(kinds - 1));
            byte below = M.U8(unchecked(kinds - 2));
            return top == below && top == StackLayout.Int;
        }

        // ---- variables ----

        private uint Descriptor(uint w, uint v)
        {
            uint h = M.U32(w + WorkerLayout.Header);
            uint table = unchecked(M.U32(h + HeaderLayout.Vars) + M.U32(w + WorkerLayout.Block));
            return unchecked(table + v * VarLayout.Size);
        }

        private uint VarWord(uint w, uint v) => M.U32(Descriptor(w, v));
        private uint VarType(uint w, uint v) => VarLayout.Kind(VarWord(w, v));

        private uint Area(uint w, uint field, uint off) =>
            unchecked(M.U32(M.U32(w + WorkerLayout.Header) + field) + off + M.U32(w + WorkerLayout.Block));

        /// <summary><c>AtelGetRealVarAdrs(worker, word)</c>: where the variable a location word names is.</summary>
        public uint RealVarAddress(uint w, uint word)
        {
            uint off = VarLayout.Offset(word);
            uint c = Ctx;
            unchecked
            {
                switch (VarLayout.Storage(word))
                {
                    case 0: return off + M.U32(c + CtrlLayout.Storage0);
                    case 1: return off + M.U32(c + CtrlLayout.Storage1);
                    case 2: return Area(w, HeaderLayout.Storage2, off);
                    case 3:
                        uint f = M.U32(c + CtrlLayout.VarAddress);
                        return f == 0 ? Area(w, HeaderLayout.Storage3, off) : Host.Call(f, 2, w, off);
                    case 4: return Area(w, HeaderLayout.Storage4, off);
                    case 5: return w + WorkerLayout.Storage5 + off;
                    case 6:
                        uint b = M.U32(w + WorkerLayout.Block);
                        return M.U32(b + BlockLayout.Storage6) + off + b;
                    default: return 0;
                }
            }
        }

        private uint ValueAddress(uint w, uint v, int index)
        {
            uint d = Descriptor(w, v);
            uint word = M.U32(d);
            ushort len = M.U16(d + VarLayout.Length);
            uint at = RealVarAddress(w, word);
            uint i = unchecked((uint)VarLayout.ClampIndex(index, len));
            return unchecked(VarLayout.ElementSize(VarLayout.Kind(word)) * i + at);
        }

        private uint ReadElement(uint kind, uint at) => kind switch
        {
            VarLayout.U8 or VarLayout.I8 => M.U8(at),
            VarLayout.U16 or VarLayout.I16 => M.U16(at),
            VarLayout.U32 or VarLayout.I32 or VarLayout.F32 => M.U32(at),
            _ => 0,
        };

        private void WriteElement(uint at, uint bytes, int width)
        {
            switch (width)
            {
                case 1: M.W8(at, (byte)bytes); break;
                case 2: M.W16(at, (ushort)bytes); break;
                default: M.W32(at, bytes); break;
            }
        }

        private uint GetValueInt(uint w, uint v, int index)
        {
            uint at = ValueAddress(w, v, index);
            uint kind = VarType(w, v);
            return X87.ValueInt(kind, ReadElement(kind, at));
        }

        private uint GetValueFloat(uint w, uint v, int index)
        {
            uint at = ValueAddress(w, v, index);
            uint kind = VarType(w, v);
            return X87.ValueFloat(kind, ReadElement(kind, at));
        }

        private void SetValueInt(uint w, uint v, int index, int value, bool clamp)
        {
            uint at = ValueAddress(w, v, index);
            uint kind = VarType(w, v);
            if (X87.StoreInt(kind, value, clamp, out uint bytes, out int width)) WriteElement(at, bytes, width);
        }

        private void SetValueFloat(uint w, uint v, int index, uint bits, bool clamp)
        {
            uint at = ValueAddress(w, v, index);
            uint kind = VarType(w, v);
            if (X87.StoreFloat(kind, bits, clamp, out uint bytes, out int width)) WriteElement(at, bytes, width);
        }

        private void PushVar(uint w, uint s, uint v, int index)
        {
            if (VarType(w, v) == VarLayout.F32) PushFloat(s, GetValueFloat(w, v, index));
            else PushInt(s, GetValueInt(w, v, index));
        }

        private void StoreVar(uint w, uint s, uint v, uint mode)
        {
            bool clamp = (mode & 1) != 0;
            uint loc = VarWord(w, v);
            RealVarAddress(w, loc); // the original resolves it once for nothing (the callback runs)
            if ((loc & 0xf0000000) == 0x60000000)
            {
                uint value = PopFloat(s);
                int at = (mode & 0x80) == 0 ? 0 : unchecked((int)PopInt(s));
                SetValueFloat(w, v, at, value, clamp);
            }
            else
            {
                int value = unchecked((int)PopInt(s));
                int at = (mode & 0x80) == 0 ? 0 : unchecked((int)PopInt(s));
                SetValueInt(w, v, at, value, clamp);
            }
        }

        private void PushVarRef(uint w, uint s, uint v)
        {
            uint d = Descriptor(w, v);
            uint loc = M.U32(d);
            int index = unchecked((int)PopInt(s));
            ushort len = M.U16(d + VarLayout.Length);
            uint r = unchecked(VarLayout.ElementSize(VarLayout.Kind(loc)) * (uint)VarLayout.ClampIndex(index, len) + loc);
            PushInt(s, r);
        }

        // ---- the interpreter ----

        private enum Next { Advance, Stay }

        private sealed class Run
        {
            public uint W, L, S, Mode, Cont, Result, YieldOk;
            public int OpByte;
        }

        private void SetFlags(uint w, ushort keep, ushort set) =>
            M.W16(w + WorkerLayout.Flags, (ushort)((M.U16(w + WorkerLayout.Flags) & keep) | set));

        private uint Call(uint sym, int count, uint a0 = 0, uint a1 = 0, uint a2 = 0, uint a3 = 0) =>
            Host.Call(sym, count, a0, a1, a2, a3);

        /// <summary><c>Script_Run(worker, mode, callbacks)</c>: runs worker <paramref name="w"/>'s current level until it
        /// waits, ends or empties its stack. Returns 1 when its speed accumulator reached 1 this run (and, with
        /// <paramref name="mode"/> 1, the debugger's bits 14-15).</summary>
        public uint ScriptRun(uint w, uint mode, uint callbacks)
        {
            if (M.U32(AtelGlobals.RunMutex) == uint.MaxValue)
            {
                uint mx = Call(AtelCalls.MutexCreate, 0);
                M.W32(AtelGlobals.RunMutex, mx);
            }
            Call(AtelCalls.MutexLock, 1, M.U32(AtelGlobals.RunMutex));
            ushort flags = M.U16(w + WorkerLayout.Flags);
            bool skip = (flags & 2) == 0
                || ((flags & 4) == 0 && (M.U8(w + WorkerLayout.Flags2) & 0x40) == 0 && Call(AtelCalls.MsBattleCheck, 0) != 0)
                || (M.U8(Ctx + CtrlLayout.Mode) & 3) switch
                {
                    1 => true,
                    2 => (M.U16(w + WorkerLayout.Flags2) & 0x8000) == 0,
                    _ => false,
                };
            if (skip)
            {
                Call(AtelCalls.MutexUnlock, 1, M.U32(AtelGlobals.RunMutex));
                return 0;
            }
            uint l = WorkerLevel(w, M.U8(w + WorkerLayout.Level));
            var r = new Run { W = w, L = l, S = w + WorkerLayout.Stack, Mode = mode, Cont = 0, Result = 1, YieldOk = 1, OpByte = -1 };
            uint x = X87.Binary(M.U32(w + WorkerLayout.Speed), M.U32(AtelGlobals.GameSpeed), '*');
            uint acc = X87.Binary(x, M.U32(w + WorkerLayout.SpeedAccumulator), '+');
            if (X87.AtLeastOne(x))
            {
                acc = X87.Binary(acc, X87.One, '-');
                r.Cont = 1;
            }
            M.W32(w + WorkerLayout.SpeedAccumulator, acc);
            if (!X87.AtLeastOne(acc)) r.Result = 0;
            if (callbacks != 0)
            {
                uint f = M.U32(Ctx + CtrlLayout.RunBegin);
                Call(f, 2, w, l);
            }
            if (!Wait(r)) return Finish(r, callbacks, false);
            SetFlags(w, 0xe7ff, 0x400);
            uint count = 0;
            while (true)
            {
                count++;
                if (count > 0x10000)
                {
                    SetFlags(w, 0xf7ff, 0x1400);
                    r.Cont = 0;
                    SetError(0);
                    if (count > 0x20000)
                        throw new AtelFaultException($"worker {w:x8} loops past 0x20000 instructions with a full stack: the game hangs here");
                }
                if (r.Cont == 0)
                {
                    bool empty = M.I32(r.S + StackLayout.Depth) == 0;
                    if (r.Mode == 1)
                    {
                        if (empty) return Finish(r, callbacks, true);
                        r.YieldOk = 0;
                        return Finish(r, callbacks, false);
                    }
                    if (empty) return Finish(r, callbacks, true);
                }
                uint pc = M.U32(l + LevelLayout.Pc);
                byte b0 = M.U8(pc);
                byte op;
                uint operand;
                if ((b0 & 0x80) == 0)
                {
                    op = b0;
                    operand = 0;
                }
                else
                {
                    op = (byte)(b0 & 0x7f);
                    operand = M.U16(unchecked(pc + 1));
                }
                r.YieldOk = 1;
                Next next;
                while (true)
                {
                    if (op > Last)
                    {
                        SetError(0);
                        next = Next.Stay;
                        break;
                    }
                    if (op == 0x40)
                    {
                        if (Breakpoint(r, out byte o, out uint xo))
                        {
                            op = o;
                            operand = xo;
                            continue;
                        }
                        next = Next.Stay;
                        break;
                    }
                    Trace(w, pc, op, operand);
                    Instructions++;
                    OnInstruction?.Invoke(w, pc, op, operand);
                    next = Execute(r, op, operand);
                    break;
                }
                if (next == Next.Advance) Advance(r);
                r.OpByte = -1;
                if (r.Mode == 1)
                {
                    if (r.Cont != 0) r.Result |= 0x4000;
                    r.Result &= 0xc000;
                    r.Cont = 0;
                }
            }
        }

        /// <summary>The wait states before a level runs: false when it still waits.</summary>
        private bool Wait(Run r)
        {
            uint l = r.L;
            while (true)
            {
                switch (M.U8(l + LevelLayout.State))
                {
                    case 0: return true;
                    case 1:
                    {
                        uint q = SearchReplySignal(r.W, l);
                        if (q == 0) return false;
                        uint id = M.U16(r.W + WorkerLayout.Id);
                        FreeSignal(id, q);
                        M.W8(l + LevelLayout.State, 0);
                        return true;
                    }
                    case 2:
                    {
                        int other = M.U16(l + LevelLayout.WaitWorker);
                        uint wk = BasicWork(other);
                        ushort entry = M.U16(l + LevelLayout.WaitEntry);
                        uint p = M.U32(wk + WorkerLayout.SignalQueue);
                        while (p != 0)
                        {
                            uint nx = M.U32(p);
                            if (M.U8(p + SignalLayout.Kind) != 3 && M.U16(p + SignalLayout.Entry) == entry) return false;
                            p = nx;
                        }
                        M.W8(l + LevelLayout.State, 0);
                        break;
                    }
                    default: return false;
                }
            }
        }

        private uint Finish(Run r, uint callbacks, bool idle)
        {
            uint w = r.W;
            uint y = idle || M.I32(r.S + StackLayout.Depth) == 0 ? r.YieldOk : 0;
            uint lvl = WorkerLevel(w, M.U8(w + WorkerLayout.Level));
            if (callbacks != 0)
            {
                uint f = M.U32(Ctx + CtrlLayout.RunEnd);
                Call(f, 2, w, lvl);
            }
            ushort f2 = M.U16(w + WorkerLayout.Flags);
            ushort bit = (ushort)((y << 3) & 8);
            M.W16(w + WorkerLayout.Flags, (ushort)((f2 & ~8) | bit));
            Call(AtelCalls.MutexUnlock, 1, M.U32(AtelGlobals.RunMutex));
            return r.Result;
        }

        private void Advance(Run r)
        {
            uint l = r.L;
            uint pc = M.U32(l + LevelLayout.Pc);
            byte b = r.OpByte < 0 ? M.U8(pc) : (byte)r.OpByte;
            M.W8(l + LevelLayout.Native, 0);
            M.W32(l + LevelLayout.Pc, unchecked(pc + (uint)((b | 0x40) >> 6)));
        }

        /// <summary>Opcode <c>40</c>: a debugger breakpoint from the ctrl work's table at <c>+0x64</c>. True with the
        /// replaced instruction to run; false to stop here.</summary>
        private bool Breakpoint(Run r, out byte op, out uint operand)
        {
            op = 0;
            operand = 0;
            r.Cont = 0;
            SetFlags(r.W, 0xe3ff, 0);
            uint pc = M.U32(r.L + LevelLayout.Pc);
            uint e = Ctx + CtrlLayout.Breakpoints;
            bool found = false;
            byte saved = 0;
            for (int k = 0; k < 4; k++)
            {
                saved = M.U8(e + 0xe);
                r.OpByte = saved;
                if (M.I32(e) >= 0 && M.U32(e + 8) == pc)
                {
                    found = true;
                    break;
                }
                e += 0x10;
            }
            if (!found) return false;
            if (M.U8(e + 0xf) == 0 && r.Mode != 1)
            {
                r.Result |= 0x8000;
                M.W8(e + 0xf, 1);
                r.Mode = 1;
                return false;
            }
            M.W8(e + 0xf, 0);
            // AtelFetchCommandMain(saved & 0x80, pc): the operand when either byte had the high bit set
            uint insnOperand = ((M.U8(pc) | saved) & 0x80) == 0 ? 0u : M.U16(unchecked(pc + 1));
            r.Cont = 1;
            op = (byte)(saved & 0x7f);
            if (op > Last)
            {
                SetError(0);
                return false;
            }
            operand = insnOperand;
            return true;
        }

        private void Jump(uint w, uint l, uint label)
        {
            int depth = M.I8(l + LevelLayout.CallDepth);
            uint owner = w;
            if (depth > 0)
            {
                uint at = unchecked(l + (uint)depth * 2 + 0x0e);
                owner = BasicWork(M.U16(at));
            }
            uint h = M.U32(owner + WorkerLayout.Header);
            uint labels = unchecked(M.U32(h + HeaderLayout.Labels) + M.U32(owner + WorkerLayout.Block));
            uint off = M.U32(unchecked(labels + label * 4));
            M.W8(l + LevelLayout.Native, 0);
            M.W32(l + LevelLayout.Pc, unchecked(Code(w) + off));
        }

        /// <summary>The planted mismatch (<see cref="PlantAt"/>): the first integer result the interpreter computes
        /// from two operands (logic <c>01</c>/<c>02</c>, arithmetic <c>03</c>-<c>05</c>, <c>12</c>-<c>18</c>, an integer
        /// compare <c>06</c>-<c>0f</c>, a bit test <c>10</c>/<c>11</c>) from instruction <see cref="PlantAt"/> on gets
        /// bit 0 flipped, once. A flipped compare also turns the jump that reads it.</summary>
        private uint Plant(Run r, byte op, uint a, uint b, uint v)
        {
            if (PlantAt < 0 || Instructions < PlantAt) return v;
            Planted = $"worker {M.U16(r.W + WorkerLayout.Id)} pc {M.U32(r.L + LevelLayout.Pc):x8}: "
                + $"op {op:x2}({a}, {b}) = {v}, planted {v ^ 1}";
            PlantAt = -1;
            return v ^ 1;
        }

        private Next Execute(Run r, byte op, uint operand)
        {
            uint w = r.W, l = r.L, s = r.S;
            switch (op)
            {
                case 0x00: case 0x1d: case 0x1e: case 0x76:
                    break;
                case 0x01: case 0x02:
                {
                    uint b = PopInt(s), a = PopInt(s);
                    bool v = op == 0x01 ? a != 0 || b != 0 : a != 0 && b != 0;
                    PushInt(s, Plant(r, op, a, b, v ? 1u : 0u));
                    break;
                }
                case 0x03: case 0x04: case 0x05: case 0x12: case 0x13: case 0x18:
                {
                    uint b = PopInt(s), a = PopInt(s);
                    PushInt(s, Plant(r, op, a, b, X87.IntBinary(op, a, b)));
                    break;
                }
                case >= 0x06 and <= 0x0f:
                {
                    bool v;
                    if (TopTwoInts(s))
                    {
                        uint b = PopInt(s), a = PopInt(s);
                        PushInt(s, Plant(r, op, a, b, X87.IntCompare(op, a, b) ? 1u : 0u));
                        break;
                    }
                    else
                    {
                        uint b = PopFloat(s), a = PopFloat(s);
                        v = X87.FloatCompare(op, a, b);
                    }
                    PushInt(s, v ? 1u : 0u);
                    break;
                }
                case 0x10: case 0x11:
                {
                    uint b = PopInt(s), a = PopInt(s);
                    PushInt(s, Plant(r, op, a, b, X87.BitTest(op, a, b) ? 1u : 0u));
                    break;
                }
                case >= 0x14 and <= 0x17:
                    if (TopTwoInts(s))
                    {
                        uint b = PopInt(s), a = PopInt(s);
                        PushInt(s, Plant(r, op, a, b, X87.IntBinary(op, a, b)));
                    }
                    else
                    {
                        uint b = PopFloat(s), a = PopFloat(s);
                        PushFloat(s, X87.FloatBinary(op, a, b));
                    }
                    break;
                case 0x19:
                    PushInt(s, PopInt(s) == 0 ? 1u : 0u);
                    break;
                case 0x1a:
                    PushFloat(s, X87.Negate(PopFloat(s)));
                    break;
                case 0x1c:
                    PushInt(s, ~PopInt(s));
                    break;
                case 0x1b: case 0x41: case 0x42: case 0x43: case 0x44:
                    SetError(0);
                    return Next.Stay;
                case 0x1f: PushVar(w, s, operand, 0); break;
                case 0x20: StoreVar(w, s, operand, 0); break;
                case 0x21: StoreVar(w, s, operand, 1); break;
                case 0x22:
                {
                    int i = unchecked((int)PopInt(s));
                    PushVar(w, s, operand, i);
                    break;
                }
                case 0x23: StoreVar(w, s, operand, 0x80); break;
                case 0x24: StoreVar(w, s, operand, 0x81); break;
                case 0x25: M.W32(l + LevelLayout.FloatAcc, PopFloat(s)); break;
                case 0x26: PushFloat(s, X87.ThroughX87(M.U32(l + LevelLayout.FloatAcc))); break;
                case 0x27: PushVarRef(w, s, operand); break;
                case 0x28: PushInt(s, M.U32(l + LevelLayout.A)); break;
                case 0x29: PushInt(s, M.U32(l + LevelLayout.B)); break;
                case 0x2a: M.W32(l + LevelLayout.A, PopInt(s)); break;
                case 0x2b: PushInt(s, TopInt(s, false)); break;
                case 0x2c: M.W32(l + LevelLayout.B, PopInt(s)); break;
                case 0x2d: case 0x2f:
                {
                    uint field = op == 0x2d ? HeaderLayout.Ints : HeaderLayout.Floats;
                    uint h = M.U32(w + WorkerLayout.Header);
                    uint at = unchecked(M.U32(h + field) + operand * 4 + M.U32(w + WorkerLayout.Block));
                    uint v = M.U32(at);
                    if (op == 0x2d) PushInt(s, v);
                    else PushFloat(s, X87.ThroughX87(v));
                    break;
                }
                case 0x2e:
                    PushInt(s, unchecked((uint)(int)(short)(ushort)operand));
                    break;
                case 0x30: case 0x31: case 0x32: case 0x55: case 0x56: case 0x57:
                {
                    if (op >= 0x55) M.W32(l + LevelLayout.A, PopInt(s));
                    uint a = M.U32(l + LevelLayout.A);
                    bool take = op switch
                    {
                        0x30 or 0x55 => true,
                        0x31 or 0x56 => a != 0,
                        _ => a == 0,
                    };
                    if (!take) return Next.Advance;
                    Jump(w, l, operand);
                    return Next.Stay;
                }
                case 0x33:
                {
                    sbyte depth = M.I8(l + LevelLayout.CallDepth);
                    if (depth >= 3)
                    {
                        SetError(0);
                        return Next.Advance;
                    }
                    uint d = (uint)(byte)depth;
                    uint ret = unchecked(M.U32(l + LevelLayout.Pc) - Code(w) + 3);
                    M.W32(l + d * 4, ret);
                    M.W16(l + 0x10 + d * 2, (ushort)operand);
                    M.W8(l + LevelLayout.CallDepth, unchecked((byte)(depth + 1)));
                    uint callee = BasicWork(unchecked((int)operand));
                    uint ch = M.U32(callee + WorkerLayout.Header);
                    uint cb = M.U32(callee + WorkerLayout.Block);
                    uint entry = M.U32(unchecked(cb + M.U32(ch + HeaderLayout.Entries)));
                    M.W8(l + LevelLayout.Native, 0);
                    M.W32(l + LevelLayout.Pc, unchecked(Code(w) + entry));
                    return Next.Stay;
                }
                case 0x34:
                {
                    sbyte depth = M.I8(l + LevelLayout.CallDepth);
                    if (depth <= 0)
                    {
                        SetError(0);
                        return Next.Advance;
                    }
                    uint d = (uint)(byte)(depth - 1);
                    uint ret = M.U32(l + d * 4);
                    M.W8(l + LevelLayout.Native, 0);
                    M.W32(l + LevelLayout.Pc, unchecked(Code(w) + ret));
                    M.W8(l + LevelLayout.CallDepth, unchecked((byte)(depth - 1)));
                    return Next.Stay;
                }
                case 0x35: case 0x58:
                {
                    SetFlags(w, 0xe7ff, 0x400);
                    r.Cont = 0;
                    uint args = l + LevelLayout.WaitEntry;
                    switch (M.U8(l + LevelLayout.Native))
                    {
                        case 0:
                            M.W8(l + LevelLayout.Native, 1);
                            // Script_CallNative: a group 6 (camera) native sets flag 0x20 unless 0x10 is set
                            if (operand >> 12 == 6)
                            {
                                ushort f2 = M.U16(w + WorkerLayout.Flags2);
                                if ((f2 & 0x10) == 0) M.W16(w + WorkerLayout.Flags2, (ushort)(f2 | 0x20));
                            }
                            Host.NativeStart(operand, w, args, s);
                            break;
                        case 1:
                            break;
                        default:
                            return Next.Stay;
                    }
                    byte p = Host.NativePoll(operand, w, args);
                    if ((p & 2) != 0) r.YieldOk = 0;
                    if ((p & 4) != 0) r.Cont = 1;
                    if ((p & 1) == 0) return Next.Stay;
                    // Script_FinishNative: the handler's result, pushed by the interpreter
                    var (kind, value) = Host.NativeFinish(operand, w, args, s);
                    if (kind == NativeResultKind.Float) PushFloat(s, value);
                    else PushInt(s, kind == NativeResultKind.Int ? value : 0u);
                    NativesFinished++;
                    M.W8(l + LevelLayout.Native, 0);
                    if (op == 0x58) M.W32(l + LevelLayout.FloatAcc, PopFloat(s));
                    break;
                }
                case 0x36: case >= 0x45 and <= 0x49:
                    OpReq(op, w, s);
                    break;
                case 0x37: case >= 0x4a and <= 0x4e: case 0x38: case >= 0x4f and <= 0x53:
                    r.Cont = OpReqWait(op, w, l, s);
                    SetFlags(w, 0xebff, 0x800);
                    break;
                case 0x39:
                {
                    uint entry = PopInt(s), slot = PopInt(s), lvl = PopInt(s);
                    uint to = PartyWorker(slot);
                    uint v = 0;
                    if (entry != 0 && unchecked((int)to) >= 0)
                    {
                        uint id = M.U16(w + WorkerLayout.Id);
                        v = RegisterWithoutSameLevel(new Request(id, to, 0, lvl, entry));
                    }
                    PushInt(s, v);
                    break;
                }
                case 0x3a: case 0x3b:
                {
                    uint entry = PopInt(s), slot = PopInt(s), lvl = PopInt(s);
                    uint to = PartyWorker(slot);
                    uint v = 0;
                    if (entry != 0 && unchecked((int)to) >= 0)
                    {
                        uint id = M.U16(w + WorkerLayout.Id);
                        v = RegisterWithoutSameLevel(new Request(id, to, op == 0x3a ? 1u : 2u, lvl, entry));
                    }
                    PushInt(s, v);
                    if (v != 0)
                    {
                        M.W16(l + LevelLayout.WaitEntry, (ushort)entry);
                        M.W16(l + LevelLayout.WaitWorker, (ushort)to);
                        M.W16(l + LevelLayout.WaitLevel, (ushort)lvl);
                        M.W8(l + LevelLayout.State, 1);
                    }
                    r.Cont = 0;
                    SetFlags(w, 0xebff, 0x800);
                    break;
                }
                case 0x3c: case 0x3e:
                {
                    SetFlags(w, 0xefff, 0xc00);
                    r.Cont = 0;
                    uint f = M.U32(Ctx + CtrlLayout.EndCallback);
                    uint id = M.U16(w + WorkerLayout.Id);
                    if (f != 0) Call(f, 2, id, op);
                    else ExecReturn(id, uint.MaxValue, op == 0x3e);
                    return Next.Stay;
                }
                case 0x3d: case 0x3f:
                {
                    SetFlags(w, 0xefff, 0xc00);
                    r.Cont = 0;
                    uint v = PopInt(s);
                    uint id = M.U16(w + WorkerLayout.Id);
                    ExecReturn(id, v, op == 0x3f);
                    return Next.Stay;
                }
                case 0x54:
                {
                    SetFlags(w, 0xf3ff, 0x1000);
                    r.Cont = 0;
                    uint id = M.U16(w + WorkerLayout.Id);
                    ExecReturn(id, 0, false);
                    return Next.Stay;
                }
                case >= 0x59 and <= 0x5c:
                    M.W32(w + WorkerLayout.Storage5 + (uint)(op - 0x59) * 4, PopInt(s));
                    break;
                case >= 0x5d and <= 0x66:
                    M.W32(w + WorkerLayout.FloatRegisters + (uint)(op - 0x5d) * 4, PopFloat(s));
                    break;
                case >= 0x67 and <= 0x6a:
                    PushInt(s, M.U32(w + WorkerLayout.Storage5 + (uint)(op - 0x67) * 4));
                    break;
                case >= 0x6b and <= 0x74:
                    PushFloat(s, X87.ThroughX87(M.U32(w + WorkerLayout.FloatRegisters + (uint)(op - 0x6b) * 4)));
                    break;
                case 0x75:
                    PushInt(s, M.U32(unchecked(AtelGlobals.Constants + operand * 4)));
                    break;
                case 0x77: case 0x78:
                {
                    uint entry = PopInt(s), a = PopInt(s);
                    uint to;
                    bool ok;
                    if (op == 0x77)
                    {
                        to = a;
                        ok = IsSignalQueued(a, entry);
                    }
                    else
                    {
                        to = PartyWorker(a);
                        ok = IsSignalQueued(to, entry) && unchecked((int)to) >= 0;
                    }
                    if (ok)
                    {
                        M.W16(l + LevelLayout.WaitWorker, (ushort)to);
                        M.W16(l + LevelLayout.WaitEntry, (ushort)entry);
                        SetFlags(w, 0xe7ff, 0x400);
                        r.Cont = 0;
                        M.W8(l + LevelLayout.State, 2);
                    }
                    break;
                }
                case 0x79:
                {
                    uint c = PopInt(s), b = PopInt(s), a = PopInt(s);
                    Op79(w, a, b, c);
                    break;
                }
                case 0x7a:
                {
                    uint b = PopInt(s), a = PopInt(s);
                    PushInt(s, Op7a(w, a, b));
                    break;
                }
                default:
                    throw new InvalidOperationException($"opcode {op:x2} is past the table or handled by the loop");
            }
            return Next.Advance;
        }

        // ---- signals ----

        /// <summary>A signal as the registering functions take it: sender, receiver, kind, level, entry (header words 0).</summary>
        public readonly struct Request
        {
            public readonly uint From, To, Kind, Level, Entry;
            public Request(uint from, uint to, uint kind, uint level, uint entry)
            {
                From = from; To = to; Kind = kind; Level = level; Entry = entry;
            }
        }

        private void Unlink(uint n)
        {
            uint prev = M.U32(n + SignalLayout.Prev);
            uint next = M.U32(n + SignalLayout.Next);
            if (prev != 0) M.W32(prev, next);
            if (next != 0) M.W32(next + SignalLayout.Prev, prev);
        }

        private void LinkNext(uint at, uint n)
        {
            uint next = M.U32(at);
            if (next != 0) M.W32(next + SignalLayout.Prev, n);
            M.W32(at, n);
            M.W32(n + SignalLayout.Prev, at);
            M.W32(n + SignalLayout.Next, next);
        }

        private void LinkPrev(uint at, uint n)
        {
            uint prev = M.U32(at + SignalLayout.Prev);
            if (prev != 0) M.W32(prev, n);
            M.W32(at + SignalLayout.Prev, n);
            M.W32(n + SignalLayout.Prev, prev);
            M.W32(n + SignalLayout.Next, at);
        }

        private void LinkBottom(uint head, uint n)
        {
            uint at = head;
            while (true)
            {
                uint next = M.U32(at);
                if (next == 0) break;
                at = next;
            }
            LinkNext(at, n);
        }

        private void FreeNode(uint w, uint n)
        {
            Unlink(n);
            uint f = M.U32(w + WorkerLayout.SignalFree);
            LinkNext(f, n);
        }

        /// <summary><c>AtelRegistSignalMain</c>: takes a free node of the receiver, fills it and queues it (a reply at the
        /// end, a request before the first reply or lower level). 1, or 0 without a receiver or a free node.</summary>
        public uint RegisterMain(Request r)
        {
            if (r.To == 0xffff) return 0;
            uint w = BasicWork(unchecked((int)r.To));
            bool small = IsSmall(M.U8(M.U32(w + WorkerLayout.Header)));
            uint lvl = small && unchecked((int)r.Level) >= 2 ? 1 : r.Level;
            uint n = M.U32(w + WorkerLayout.SignalFree);
            if (n == 0)
            {
                SetError(0);
                return 0;
            }
            Unlink(n);
            uint c = Ctx;
            ushort hdr, table, ctl;
            if (M.U32(c + CtrlLayout.HeaderBlocks) == 0)
            {
                hdr = M.U16(w + WorkerLayout.SignalHeader);
                table = M.U16(w + WorkerLayout.SignalHeader + 2);
                ctl = M.U16(w + WorkerLayout.SignalHeader + 4);
            }
            else
            {
                // the original stores the request's header words, which every caller leaves as stack garbage;
                // ffx-rust (and this) pass 0 (docs/formats/script.md, "Signals")
                hdr = table = ctl = 0;
            }
            M.W16(n + SignalLayout.Entry, (ushort)r.Entry);
            M.W16(n + SignalLayout.From, (ushort)r.From);
            M.W16(n + SignalLayout.To, (ushort)r.To);
            M.W8(n + SignalLayout.Kind, (byte)r.Kind);
            byte b = (byte)(((byte)lvl & 0xf) | 0x90);
            M.W16(n + SignalLayout.Header + 2, table);
            M.W8(n + SignalLayout.Level, b);
            M.W16(n + SignalLayout.Header + 4, ctl);
            M.W16(n + SignalLayout.Header, hdr);
            uint head = w + WorkerLayout.SignalQueue;
            if (r.Kind == 3)
            {
                LinkBottom(head, n);
            }
            else
            {
                uint at = M.U32(head);
                if (at == 0)
                {
                    M.W32(head, n);
                    M.W32(n + SignalLayout.Prev, head);
                    M.W32(n + SignalLayout.Next, 0);
                }
                else
                {
                    int bl = b & 0xf;
                    while (true)
                    {
                        uint next = M.U32(at);
                        if (M.U8(at + SignalLayout.Kind) == 3 || (M.U8(at + SignalLayout.Level) & 0xf) < bl)
                        {
                            LinkPrev(at, n);
                            break;
                        }
                        if (next == 0)
                        {
                            LinkNext(at, n);
                            break;
                        }
                        at = next;
                    }
                }
            }
            c = Ctx;
            if (M.U16(c + CtrlLayout.Id) == 0 && r.From != 0xffff)
            {
                uint sender = BasicWork(unchecked((int)r.From));
                if ((M.U16(sender + WorkerLayout.Flags2) & 0x1000) != 0)
                {
                    ushort f = (ushort)((M.U16(w + WorkerLayout.Flags2) & 0xfbff) | 0x200);
                    M.W16(w + WorkerLayout.Flags2, f);
                }
            }
            return 1;
        }

        private uint Register(Request r) => r.To == 0xffff ? 0 : RegisterMain(r);

        private uint RegisterWithout(Request r, bool sameLevel)
        {
            if (r.To == 0xffff) return 0;
            uint w = BasicWork(unchecked((int)r.To));
            uint n = M.U32(w + WorkerLayout.SignalQueue);
            while (n != 0)
            {
                if (M.U8(n + SignalLayout.Kind) != 3)
                {
                    bool same = sameLevel
                        ? (uint)(M.U8(n + SignalLayout.Level) & 0xf) == r.Level
                        : M.U16(n + SignalLayout.Entry) == r.Entry;
                    if (same) return 0;
                }
                n = M.U32(n);
            }
            return RegisterMain(r);
        }

        public uint RegisterWithoutSameLevel(Request r) => RegisterWithout(r, true);
        public uint RegisterWithoutSameTag(Request r) => RegisterWithout(r, false);

        private void Reply(uint w, uint n, uint lvl)
        {
            uint from = M.U16(w + WorkerLayout.Id);
            uint to = M.U16(n + SignalLayout.From);
            uint entry = M.U16(n + SignalLayout.Entry);
            if (to != 0xffff) RegisterMain(new Request(from, to, 3, lvl, entry));
        }

        /// <summary><c>AtelCancelSignals(worker, level, mode)</c>.</summary>
        public void CancelSignals(uint w, int lvl, uint mode)
        {
            uint n = M.U32(w + WorkerLayout.SignalQueue);
            while (n != 0)
            {
                uint next = M.U32(n);
                byte b = M.U8(n + SignalLayout.Level);
                int nl = b & 0xf;
                if (unchecked(lvl + 1) <= nl && !(mode == 2 && (b & 0x80) != 0))
                {
                    int st = (b >> 4) & 7;
                    byte kind = M.U8(n + SignalLayout.Kind);
                    if (st == 1 && kind == 1) Reply(w, n, (uint)nl);
                    if ((st == 1 || st == 2) && mode != 1 && kind == 2) Reply(w, n, (uint)nl);
                    if (!(mode == 1 && st == 2))
                    {
                        FreeNode(w, n);
                        if (M.U32(w + WorkerLayout.SignalCurrent) == n) M.W32(w + WorkerLayout.SignalCurrent, 0);
                    }
                }
                n = next;
            }
        }

        private void SignalReply(uint w, uint n)
        {
            if (n != 0 && M.U8(n + SignalLayout.Kind) == 1)
                Reply(w, n, (uint)(M.U8(n + SignalLayout.Level) & 0xf));
        }

        private uint SearchReplySignal(uint w, uint l)
        {
            ushort entry = M.U16(l + LevelLayout.WaitEntry);
            ushort from = M.U16(l + LevelLayout.WaitWorker);
            ushort lvl = M.U16(l + LevelLayout.WaitLevel);
            uint found = 0;
            uint n = M.U32(w + WorkerLayout.SignalQueue);
            while (n != 0)
            {
                if (M.U8(n + SignalLayout.Kind) == 3 && M.U16(n + SignalLayout.From) == from
                    && M.U16(n + SignalLayout.Entry) == entry && (M.U8(n + SignalLayout.Level) & 0xf) == lvl)
                    found = n;
                n = M.U32(n);
            }
            return found;
        }

        private void FreeSignal(uint id, uint n)
        {
            uint w = BasicWork(unchecked((int)id));
            if (n != 0) FreeNode(w, n);
        }

        private bool IsSignalQueued(uint id, uint entry)
        {
            uint w = BasicWork(unchecked((int)id));
            uint n = M.U32(w + WorkerLayout.SignalQueue);
            while (n != 0)
            {
                uint next = M.U32(n);
                if (M.U8(n + SignalLayout.Kind) != 3 && M.U16(n + SignalLayout.Entry) == entry) return true;
                n = next;
            }
            return false;
        }

        private void ChangeBinaryHeader(uint id, uint block, uint b, uint hdr)
        {
            uint w = BasicWork(unchecked((int)id));
            uint off = M.U32(unchecked(block + 0x38 + hdr * 4));
            M.W32(w + WorkerLayout.Block, block);
            M.W32(w + 8, b);
            M.W32(w + WorkerLayout.Header, unchecked(off + block));
            for (uint i = 3; i < 11; i++) M.W32(w + 4 * i, 0);
        }

        private void LevelHeader(uint w, uint l)
        {
            uint c = AtelGlobals.CtrlWorks + M.U16(l + LevelLayout.HeaderCtrl) * CtrlLayout.Size;
            uint blocks = M.U32(c + CtrlLayout.HeaderBlocks);
            if (blocks == 0) return;
            uint t = M.U16(l + LevelLayout.HeaderTable);
            uint block = M.U32(blocks + t * 4);
            uint second = M.U32(c + CtrlLayout.HeaderSecond);
            uint b = second == 0 ? 0 : M.U32(second + t * 4);
            uint id = M.U16(w + WorkerLayout.Id);
            uint hdr = M.U16(l + LevelLayout.HeaderIndex);
            ChangeBinaryHeader(id, block, b, hdr);
        }

        private uint EntryPc(uint w, uint entry)
        {
            uint h = M.U32(w + WorkerLayout.Header);
            uint block = M.U32(w + WorkerLayout.Block);
            uint table = M.U32(h + HeaderLayout.Entries);
            uint off = M.U32(unchecked(table + entry * 4 + block));
            return unchecked(M.U32(block + BlockLayout.Code) + block + off);
        }

        private static readonly uint[] MoveZeroes = { 8, 0xc, 0x14 };
        private static readonly uint[] MoveTail = { 0x34, 0x18, 0x44, 0x48 };
        private static readonly uint[] TurnZeroes = { 0x20, 0x24, 0x28, 0x2c, 0x30, 0x34 };

        private void InitLevelMove(uint w, uint l, uint n)
        {
            byte k = WorkerType(w);
            uint pos = k == 4 ? 0 : IsSmall(k) ? w + WorkerLayout.PosSmall : w + WorkerLayout.Pos;
            if (k != 1) return;
            uint mv = unchecked(w + WorkerLayout.MoveBlocks + n * LevelLayout.Size);
            uint turn = unchecked(w + (n * 0x11 + 0x219) * 4);
            M.W32(l + LevelLayout.Turn, turn);
            M.W32(l + LevelLayout.Move, mv);
            M.W16(mv, 0);
            M.W16(turn, 0);
            M.W16(mv + 2, 0);
            M.W16(turn + 2, 0);
            foreach (uint off in MoveZeroes) M.W32(mv + off, 0);
            uint p0 = X87.ThroughX87(M.U32(pos)), p1 = X87.ThroughX87(M.U32(pos + 4)), p2 = X87.ThroughX87(M.U32(pos + 8));
            M.W32(mv + 0x1c, p0); M.W32(mv + 0x28, p0);
            M.W32(mv + 0x20, p1); M.W32(mv + 0x2c, p1);
            M.W32(mv + 0x24, p2); M.W32(mv + 0x30, p2);
            foreach (uint off in MoveTail) M.W32(mv + off, 0);
            foreach (uint off in TurnZeroes) M.W32(turn + off, 0);
        }

        private void ResetLevel(uint w, uint n)
        {
            byte k = WorkerType(w);
            uint l = w + WorkerLayout.Levels + LevelIndex(k, unchecked((int)n)) * LevelLayout.Size;
            M.W8(l + LevelLayout.CallDepth, 0);
            LevelHeader(w, l);
            uint pc = EntryPc(w, 0);
            M.W8(l + LevelLayout.Native, 0);
            M.W32(l + LevelLayout.Pc, pc);
            M.W8(l + LevelLayout.State, 0);
            if (WorkerType(w) == 1) InitLevelMove(w, l, n);
            M.W32(l + LevelLayout.FloatAcc, 0);
        }

        private void StartSignal(uint w, uint n)
        {
            if (n == 0) return;
            ushort entry = M.U16(n + SignalLayout.Entry);
            byte lv = (byte)(M.U8(n + SignalLayout.Level) & 0xf);
            byte k = WorkerType(w);
            uint l = w + WorkerLayout.Levels + LevelIndex(k, lv) * LevelLayout.Size;
            M.W16(w + WorkerLayout.Entry, entry);
            M.W8(w + WorkerLayout.Level, lv);
            M.W8(l + LevelLayout.CallDepth, 0);
            M.W16(l + LevelLayout.HeaderTable, M.U16(n + SignalLayout.Header + 2));
            M.W16(l + LevelLayout.HeaderIndex, M.U16(n + SignalLayout.Header));
            M.W16(l + LevelLayout.HeaderCtrl, M.U16(n + SignalLayout.Header + 4));
            InitLevelMove(w, l, lv);
            LevelHeader(w, l);
            uint pc = EntryPc(w, entry);
            M.W8(l + LevelLayout.Native, 0);
            M.W32(l + LevelLayout.Pc, pc);
        }

        /// <summary><c>AtelDecodeSignal(worker index, level)</c>: starts the head of the worker's queue when it is a
        /// request above <paramref name="level"/> (negative: the worker's own; past 9: any), then marks every queued node
        /// seen.</summary>
        public void DecodeSignal(uint id, int level)
        {
            uint w = BasicWork(unchecked((int)id));
            ushort f = M.U16(w + WorkerLayout.Flags);
            if ((f & 2) == 0) return;
            if ((f & 4) == 0 && (M.U8(w + WorkerLayout.Flags2) & 0x40) == 0 && Call(AtelCalls.MsBattleCheck, 0) != 0) return;
            if ((M.U8(w + WorkerLayout.Flags) & 8) == 0) return;
            uint head = M.U32(w + WorkerLayout.SignalQueue);
            int lvl = level < 0 ? M.U8(w + WorkerLayout.Level) : level;
            if (lvl > 9) lvl = -1;
            if (head != 0 && M.U8(head + SignalLayout.Kind) != 3)
            {
                byte b = M.U8(head + SignalLayout.Level);
                if (lvl < (b & 0xf))
                {
                    if ((b & 0x70) == 0x10)
                    {
                        StartSignal(w, head);
                        SignalReply(w, head);
                        byte b2 = (byte)((M.U8(head + SignalLayout.Level) & 0xaf) | 0x20);
                        M.W8(head + SignalLayout.Level, b2);
                    }
                    else
                    {
                        M.W8(w + WorkerLayout.Level, (byte)(b & 0xf));
                        uint l = WorkerLevel(w, b & 0xf);
                        LevelHeader(w, l);
                    }
                    M.W32(w + WorkerLayout.SignalCurrent, head);
                }
            }
            uint n = M.U32(w + WorkerLayout.SignalQueue);
            while (n != 0)
            {
                M.W8(n + SignalLayout.Level, (byte)(M.U8(n + SignalLayout.Level) & 0x7f));
                n = M.U32(n);
            }
        }

        /// <summary><c>AtelExecReturn(worker index, level, reset)</c>: the end of the request a worker runs.</summary>
        public void ExecReturn(uint id, uint lvl, bool reset)
        {
            uint w = BasicWork(unchecked((int)id));
            uint cur = M.U32(w + WorkerLayout.SignalCurrent);
            if (cur != 0 && M.U8(cur + SignalLayout.Kind) == 2)
                Reply(w, cur, (uint)(M.U8(cur + SignalLayout.Level) & 0xf));
            cur = M.U32(w + WorkerLayout.SignalCurrent);
            if (cur != 0) FreeNode(w, cur);
            M.W32(w + WorkerLayout.SignalCurrent, 0);
            if (unchecked((int)lvl) >= 0) CancelSignals(w, unchecked((int)lvl), 2);
            DecodeSignal(id, 10);
            if (reset)
            {
                byte n = M.U8(w + WorkerLayout.Level);
                byte k = WorkerType(w);
                uint l = w + WorkerLayout.Levels + LevelIndex(k, n) * LevelLayout.Size;
                ResetLevel(w, n);
                LevelHeader(w, l);
                uint pc = EntryPc(w, 1);
                M.W8(l + LevelLayout.Native, 0);
                M.W32(l + LevelLayout.Pc, pc);
            }
            M.W16(w + WorkerLayout.Flags, (ushort)(M.U16(w + WorkerLayout.Flags) | 0x10));
        }

        private uint FindActorByChar(uint chr)
        {
            uint c = Ctx;
            int actors = M.U16(c + CtrlLayout.Actors);
            for (int i = 0; i < actors; i++)
            {
                uint w = BasicWork(i);
                if (M.U32(w + WorkerLayout.BindPc) == chr) return (uint)i;
            }
            return uint.MaxValue;
        }

        private uint PartyWorker(uint slot)
        {
            int s = unchecked((int)slot);
            if (s < 0 || s >= 3) return uint.MaxValue;
            byte chr = M.U8(AtelGlobals.SaveInParty + slot);
            if (chr == 0xff) return uint.MaxValue;
            return FindActorByChar(chr);
        }

        private uint Gate(byte op, byte formBase)
        {
            if (unchecked((byte)(op - formBase)) < 3)
            {
                uint f = M.U32(Ctx + CtrlLayout.ReqGate);
                return Call(f, 0);
            }
            return 1;
        }

        private uint RegisterForm(byte op, byte f0, byte f1, byte f2, byte f3, Request r)
        {
            if (op == f0 || op == f2) return Register(r);
            if (op == f1 || op == f3) return RegisterWithoutSameTag(r);
            return RegisterWithoutSameLevel(r);
        }

        private void OpReq(byte op, uint w, uint s)
        {
            uint ok = Gate(op, 0x47);
            uint entry = PopInt(s), to = PopInt(s), lvl = PopInt(s);
            uint scenario = M.U16(AtelGlobals.SaveScenario);
            Call(AtelCalls.ReqHook, 4, scenario, entry, to, lvl);
            uint v = 0;
            if (ok != 0 && entry != 0)
            {
                uint id = M.U16(w + WorkerLayout.Id);
                v = RegisterForm(op, 0x45, 0x46, 0x48, 0x49, new Request(id, to, 0, lvl, entry));
            }
            PushInt(s, v);
        }

        private uint OpReqWait(byte op, uint w, uint l, uint s)
        {
            bool sw = op == 0x37 || (op >= 0x4a && op <= 0x4e);
            uint kind = sw ? 1u : 2u;
            byte formBase = sw ? (byte)0x4a : (byte)0x4f;
            uint ok = Gate(op, (byte)(formBase + 2));
            uint entry = PopInt(s), to = PopInt(s), lvl = PopInt(s);
            uint v = 0;
            if (ok != 0 && entry != 0)
            {
                uint id = M.U16(w + WorkerLayout.Id);
                v = RegisterForm(op, formBase, (byte)(formBase + 1), (byte)(formBase + 3), (byte)(formBase + 4),
                    new Request(id, to, kind, lvl, entry));
            }
            PushInt(s, v);
            if (v != 0)
            {
                M.W16(l + LevelLayout.WaitEntry, (ushort)entry);
                M.W16(l + LevelLayout.WaitWorker, (ushort)to);
                M.W16(l + LevelLayout.WaitLevel, (ushort)lvl);
                M.W8(l + LevelLayout.State, 1);
            }
            return 0;
        }

        private void Op79(uint w, uint var, uint index, uint value)
        {
            uint at = RealVarAddress(w, var);
            if (M.U32(w + WorkerLayout.TriggerTable) == 0)
            {
                uint d = AtelGlobals.TriggerDefaults(WorkerType(w));
                Span<byte> v = stackalloc byte[16];
                M.ReadBytes(d, v);
                M.WriteBytes(at, v);
            }
            uint i = unchecked((int)index) >= 8 ? 7 : index;
            M.W16(unchecked(at + i * 2), (ushort)value);
            M.W32(w + WorkerLayout.TriggerTable, at);
        }

        private uint Op7a(uint w, uint key, uint value)
        {
            if (!IsSmall(WorkerType(w))) return 0;
            uint t = M.U32(w + WorkerLayout.LineTable);
            if (t == 0) return 0;
            int i = M.U16(t) == key ? 0 : -1;
            for (uint j = 1; j < 7; j++)
                if (M.U16(t + j * 8) == key) i = (int)j;
            if (M.U16(t + 7 * 8) == key)
            {
                i = 7;
            }
            else if (i < 0)
            {
                for (uint j = 0; j < 7; j++)
                    if (SlotFree(t, j)) i = (int)j;
                if (SlotFree(t, 7)) i = 7;
                else if (i < 0) return 0;
            }
            uint at = t + (uint)i * 8;
            M.W16(at, (ushort)key);
            M.W16(at + 2, (ushort)value);
            M.W8(at + 4, 3);
            return 1;
        }

        private bool SlotFree(uint t, uint j) => M.U16(t + j * 8) == 0xffff || M.U16(t + j * 8 + 2) == 0;
    }
}
