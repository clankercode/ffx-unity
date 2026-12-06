// FFXU (lane C2, atel-vm): names an address of the Atel VM's state the way the shadow reports it.
#nullable enable
using System.Globalization;

namespace FFXU.Game.Atel.Vm
{
    /// <summary>
    /// Turns an address into a path of the VM's state (<c>ctrl[0].worker[3].level[1].pc</c>,
    /// <c>ctrl[0].storage0[0x0a00]</c>), reading only what <paramref name="m"/> holds; an address it cannot place keeps
    /// its hex form (<c>0x01326b28</c>).
    /// </summary>
    public static class AtelPaths
    {
        public static string Name(AtelMemory m, uint addr)
        {
            try
            {
                if (addr >= AtelGlobals.CtrlWorks && addr < AtelGlobals.CtrlWorks + CtrlLayout.Size * CtrlLayout.Count)
                {
                    uint k = (addr - AtelGlobals.CtrlWorks) / CtrlLayout.Size;
                    return $"ctrl[{k}].0x{addr - AtelGlobals.CtrlWorks - k * CtrlLayout.Size:x}";
                }
                for (uint k = 0; k < CtrlLayout.Count; k++)
                {
                    uint c = AtelGlobals.CtrlWorks + k * CtrlLayout.Size;
                    if (!m.Has(c + CtrlLayout.Work) || !m.Has(c + CtrlLayout.Workers)) continue;
                    if (Storage(m, c, CtrlLayout.Storage0, addr, out uint s0)) return $"ctrl[{k}].storage0[0x{s0:x}]";
                    if (Storage(m, c, CtrlLayout.Storage1, addr, out uint s1)) return $"ctrl[{k}].storage1[0x{s1:x}]";
                    uint work = m.U32(c + CtrlLayout.Work);
                    if (work == 0 || addr < work) continue;
                    ushort count = m.U16(c + CtrlLayout.Workers);
                    if (!m.Has(c + CtrlLayout.Actors)) continue;
                    ushort actors = m.U16(c + CtrlLayout.Actors), c5b8 = m.U16(c + CtrlLayout.Class5b8);
                    ushort c558 = m.U16(c + CtrlLayout.Class558), c2e8 = m.U16(c + CtrlLayout.Class2e8);
                    for (int i = count - 1; i >= 0; i--)
                    {
                        uint w = unchecked(work + AtelVm.WorkerOffset(i, actors, c5b8, c558, c2e8));
                        if (addr < w) continue;
                        uint off = addr - w;
                        if (off >= 0xb58) break;
                        return $"ctrl[{k}].worker[{i}].{WorkerField(off)}";
                    }
                }
            }
            catch (MissingMemoryException) { }
            return "0x" + addr.ToString("x8", CultureInfo.InvariantCulture);
        }

        private static bool Storage(AtelMemory m, uint c, uint field, uint addr, out uint off)
        {
            off = 0;
            if (!m.Has(c + field)) return false;
            uint s = m.U32(c + field);
            // storage 0 is the save's event block (0x1000 bytes covers what the scripts use); storage 1 likewise
            if (s == 0 || addr < s || addr - s >= 0x1000) return false;
            off = addr - s;
            return true;
        }

        /// <summary>A worker's field at <paramref name="off"/> from its start.</summary>
        public static string WorkerField(uint off)
        {
            if (off >= WorkerLayout.Levels && off < WorkerLayout.Levels + 9 * LevelLayout.Size)
            {
                uint n = (off - WorkerLayout.Levels) / LevelLayout.Size;
                uint f = off - WorkerLayout.Levels - n * LevelLayout.Size;
                string name = f switch
                {
                    < 0x0c => $"return[{f / 4}]",
                    >= 0x10 and < 0x16 => $"callee[{(f - 0x10) / 2}]",
                    >= LevelLayout.Pc and < LevelLayout.Pc + 4 => "pc",
                    LevelLayout.CallDepth => "callDepth",
                    LevelLayout.Native => "native",
                    LevelLayout.State => "wait",
                    >= LevelLayout.A and < LevelLayout.A + 4 => "a",
                    >= LevelLayout.B and < LevelLayout.B + 4 => "b",
                    >= LevelLayout.FloatAcc and < LevelLayout.FloatAcc + 4 => "floatAcc",
                    >= LevelLayout.WaitEntry and < LevelLayout.WaitEntry + 6 => "waitOn",
                    _ => $"0x{f:x}",
                };
                return $"level[{n}].{name}";
            }
            if (off >= WorkerLayout.Stack && off < WorkerLayout.Stack + StackLayout.Values)
                return "stack.depth";
            if (off >= WorkerLayout.Stack + StackLayout.Values && off < WorkerLayout.Stack + StackLayout.Kinds)
                return $"stack[{(off - WorkerLayout.Stack - StackLayout.Values) / 4}]";
            if (off >= WorkerLayout.Stack + StackLayout.Kinds && off < WorkerLayout.Stack + StackLayout.Kinds + StackLayout.Slots)
                return $"stack.kind[{off - WorkerLayout.Stack - StackLayout.Kinds}]";
            return off switch
            {
                >= WorkerLayout.Storage5 and < WorkerLayout.FloatRegisters => $"local[0x{off - WorkerLayout.Storage5:x}]",
                >= WorkerLayout.FloatRegisters and < WorkerLayout.SignalQueue => $"floatReg[{(off - WorkerLayout.FloatRegisters) / 4}]",
                >= WorkerLayout.SignalQueue and < WorkerLayout.SignalQueue + 4 => "signals.queue",
                >= WorkerLayout.SignalFree and < WorkerLayout.SignalFree + 4 => "signals.free",
                >= WorkerLayout.SignalCurrent and < WorkerLayout.SignalCurrent + 4 => "signals.current",
                >= WorkerLayout.Speed and < WorkerLayout.Speed + 4 => "speed",
                >= WorkerLayout.SpeedAccumulator and < WorkerLayout.SpeedAccumulator + 4 => "speedAccumulator",
                >= WorkerLayout.Entry and < WorkerLayout.Entry + 2 => "entry",
                WorkerLayout.Level => "level",
                >= WorkerLayout.Flags and < WorkerLayout.Flags + 2 => "flags",
                >= WorkerLayout.Flags2 and < WorkerLayout.Flags2 + 2 => "flags2",
                _ => $"0x{off:x}",
            };
        }
    }
}
