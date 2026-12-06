using System;
using System.Collections.Generic;
using FFXU.Game.Atel.Vm;
using Xunit;

namespace FFXU.Game.Tests;

/// <summary>Lane C2 (atel-vm): the C# Atel VM on synthetic workers in a zero-filled memory.</summary>
public sealed class AtelVmTests
{
    private sealed class FakeHost : IAtelHost
    {
        public readonly List<string> Log = new();
        public readonly Queue<byte> Polls = new();
        public (NativeResultKind, uint) Result = (NativeResultKind.None, 0);
        public AtelVm? Vm;

        public uint Call(uint addr, int count, uint a0 = 0, uint a1 = 0, uint a2 = 0, uint a3 = 0)
        {
            Log.Add($"call {addr:x8}/{count}");
            return 0;
        }

        public void NativeStart(uint id, uint w, uint args, uint stack) => Log.Add($"start {id:x4}");

        public byte NativePoll(uint id, uint w, uint args)
        {
            Log.Add($"poll {id:x4}");
            return Polls.Count > 0 ? Polls.Dequeue() : (byte)1;
        }

        public (NativeResultKind Kind, uint Value) NativeFinish(uint id, uint w, uint args, uint stack)
        {
            Log.Add($"finish {id:x4}");
            return Result;
        }
    }

    /// <summary>Two full-size workers sharing one script block in ctrl work 0.</summary>
    private sealed class World
    {
        public const uint Ctrl = AtelGlobals.CtrlWorks;
        public const uint Work = 0x00300000;
        public const uint W0 = Work;
        public const uint W1 = Work + 0xb58;
        public const uint Block = 0x00500000;
        public const uint Header = Block + 0x100;
        public const uint Code = Block + 0x1000;
        public const uint VarTable = Block + 0x200;
        public const uint Entries = Block + 0x300;
        public const uint Floats = Block + 0x500;

        public readonly AtelMemory M = new() { Fill = (_, _) => true };
        public readonly FakeHost Host = new();
        public readonly AtelVm Vm;

        public World()
        {
            Vm = new AtelVm(M, Host);
            Host.Vm = Vm;
            M.W32(AtelGlobals.Context, Ctrl);
            M.W32(AtelGlobals.GameSpeed, X87.One);
            M.W16(Ctrl + CtrlLayout.Actors, 2);
            M.W16(Ctrl + CtrlLayout.Workers, 2);
            M.W32(Ctrl + CtrlLayout.Work, Work);
            M.W32(Block + BlockLayout.Code, Code - Block);
            M.W32(Header + HeaderLayout.Vars, VarTable - Block);
            M.W32(Header + HeaderLayout.Entries, Entries - Block);
            M.W32(Header + HeaderLayout.Floats, Floats - Block);
            foreach (uint w in new[] { W0, W1 })
            {
                M.W32(w + WorkerLayout.Header, Header);
                M.W32(w + WorkerLayout.Block, Block);
                M.W16(w + WorkerLayout.Id, (ushort)(w == W0 ? 0 : 1));
                M.W16(w + WorkerLayout.Flags, 2 | 4);
                M.W32(w + WorkerLayout.Speed, X87.One);
            }
        }

        /// <summary>Writes <paramref name="code"/> at <paramref name="offset"/> into the code and points worker 0's
        /// level 0 at it.</summary>
        public void Program(uint offset, params byte[] code)
        {
            M.WriteBytes(Code + offset, code);
            M.W32(Level(W0, 0) + LevelLayout.Pc, Code + offset);
        }

        public uint Level(uint w, int n) => w + WorkerLayout.Levels + (uint)n * LevelLayout.Size;

        /// <summary>Variable <paramref name="index"/>: type, storage 5 at <paramref name="offset"/>.</summary>
        public void Var(uint index, uint kind, uint offset, ushort length = 1)
        {
            M.W32(VarTable + index * VarLayout.Size, (kind << 28) | (5u << 25) | offset);
            M.W16(VarTable + index * VarLayout.Size + VarLayout.Length, length);
        }

        public uint Run(uint w = W0) => Vm.ScriptRun(w, 0, 0);
    }

    private static byte[] PushI(short v) => new byte[] { 0xae, (byte)v, (byte)(v >> 8) };
    private static byte[] Op(byte op, ushort operand) => new byte[] { (byte)(op | 0x80), (byte)operand, (byte)(operand >> 8) };

    private static byte[] Cat(params object[] parts)
    {
        var r = new List<byte>();
        foreach (var p in parts)
        {
            if (p is byte b) r.Add(b);
            else if (p is int i) r.Add((byte)i);
            else r.AddRange((byte[])p);
        }
        return r.ToArray();
    }

    [Fact]
    public void IntegerArithmeticStoresIntoAVariableAndEnds()
    {
        var t = new World();
        t.Var(0, VarLayout.I32, 0);
        t.Program(0, Cat(PushI(2), PushI(3), 0x14, PushI(4), 0x16, Op(0x20, 0), 0x3c));
        uint result = t.Run();
        Assert.Equal(20u, t.M.U32(World.W0 + WorkerLayout.Storage5));
        Assert.Equal(7, t.Vm.Instructions);
        // speed 1 from an empty accumulator runs and leaves 0 behind: not "reached 1"
        Assert.Equal(0u, result);
        Assert.Equal(0u, t.M.U32(World.W0 + WorkerLayout.SpeedAccumulator));
        Assert.Equal(0, t.M.I32(World.W0 + WorkerLayout.Stack));
        Assert.NotEqual(0, t.M.U16(World.W0 + WorkerLayout.Flags) & 0x10);
        // the run lock and the battle check bracket the run, in ffx-rust's order
        Assert.Equal($"call {AtelCalls.MutexLock:x8}/1", t.Host.Log[0]);
        Assert.Equal($"call {AtelCalls.MutexUnlock:x8}/1", t.Host.Log[^1]);
        var trail = t.Vm.LastInstructions(World.W0);
        Assert.Equal(7, trail.Length);
        Assert.Equal(0x3c, trail[^1].Opcode);
    }

    [Fact]
    public void NarrowVariablesClampOrWrap()
    {
        var t = new World();
        t.Var(0, VarLayout.U8, 0);
        t.Var(1, VarLayout.U8, 1);
        // 300 stored plain keeps the low byte, stored with clamp (21) saturates
        t.Program(0, Cat(PushI(300), Op(0x20, 0), PushI(300), Op(0x21, 1), 0x3c));
        t.Run();
        Assert.Equal(300 & 0xff, t.M.U8(World.W0 + WorkerLayout.Storage5));
        Assert.Equal(0xff, t.M.U8(World.W0 + WorkerLayout.Storage5 + 1));
    }

    [Fact]
    public void ComparisonsPickIntOrFloatFromTheTopTwoSlots()
    {
        var t = new World();
        t.Var(0, VarLayout.I32, 0);
        t.Var(1, VarLayout.I32, 4);
        t.M.W32(World.Floats, X87.DefaultNan);
        // -1 < 1 signed (0b); NaN != 1.0 is true on the x87's inverted test (07)
        t.Program(0, Cat(PushI(-1), PushI(1), 0x0b, Op(0x20, 0), Op(0x2f, 0), PushI(1), 0x07, Op(0x20, 1), 0x3c));
        t.Run();
        Assert.Equal(1u, t.M.U32(World.W0 + WorkerLayout.Storage5));
        Assert.Equal(1u, t.M.U32(World.W0 + WorkerLayout.Storage5 + 4));
    }

    [Fact]
    public void JumpsFollowTheLabelTable()
    {
        var t = new World();
        t.M.W32(World.Header + HeaderLayout.Labels, 0x600);
        t.M.W32(World.Block + 0x600 + 4, 0x40);
        t.Var(0, VarLayout.I32, 0);
        // jump to label 1 over a store of 9; at label 1 store 5
        t.Program(0, Cat(Op(0x30, 1), PushI(9), Op(0x20, 0), 0x3c));
        t.M.WriteBytes(World.Code + 0x40, Cat(PushI(5), Op(0x20, 0), 0x3c));
        t.Run();
        Assert.Equal(5u, t.M.U32(World.W0 + WorkerLayout.Storage5));
    }

    [Fact]
    public void CallAndReturnUseTheLevelSlots()
    {
        var t = new World();
        uint l = t.Level(World.W0, 0);
        t.M.W32(World.Entries, 0x80); // worker 1's entry 0 (same header)
        t.M.WriteBytes(World.Code + 0x80, new byte[] { 0x34 });
        t.Program(0, Cat(Op(0x33, 1), 0x3c));
        t.Run();
        Assert.Equal(3u, t.M.U32(l + LevelLayout.Returns));
        Assert.Equal(1, t.M.U16(l + LevelLayout.Callees));
        Assert.Equal(0, t.M.U8(l + LevelLayout.CallDepth));
        var trail = t.Vm.LastInstructions(World.W0);
        Assert.Equal(new byte[] { 0x33, 0x34, 0x3c }, Array.ConvertAll(trail, e => e.Opcode));
        Assert.Equal(World.Code + 0x80, trail[1].Pc);
    }

    [Fact]
    public void CallsDeeperThanThreeSetTheErrorAndGoOn()
    {
        var t = new World();
        uint l = t.Level(World.W0, 0);
        t.M.W8(l + LevelLayout.CallDepth, 3);
        t.M.W32(AtelGlobals.Error, 0x55);
        t.Program(0, Cat(Op(0x33, 1), 0x3c));
        t.Run();
        Assert.Equal(0u, t.M.U32(AtelGlobals.Error));
        Assert.Equal(3, t.M.U8(l + LevelLayout.CallDepth));
    }

    [Fact]
    public void NativesStartOncePollUntilDoneAndPushTheirResult()
    {
        var t = new World();
        uint l = t.Level(World.W0, 0);
        t.Host.Polls.Enqueue(0); // not done: the level yields here
        t.Host.Polls.Enqueue(1);
        t.Host.Result = (NativeResultKind.Float, 0x7f800001); // a signalling NaN
        t.Program(0, Cat(Op(0x58, 0x1234), 0x3c));
        t.Run();
        Assert.Equal(1, t.M.U8(l + LevelLayout.Native));
        Assert.Equal(World.Code, t.M.U32(l + LevelLayout.Pc));
        t.Run();
        Assert.Equal(new[] { "start 1234", "poll 1234", "poll 1234", "finish 1234" },
            t.Host.Log.FindAll(s => !s.StartsWith("call", StringComparison.Ordinal)));
        // 58 pops the result as f32 through the x87: the NaN comes back quiet
        Assert.Equal(0x7fc00001u, t.M.U32(l + LevelLayout.FloatAcc));
        Assert.Equal(0, t.M.U8(l + LevelLayout.Native));
        Assert.Equal(1, t.Vm.NativesFinished);
    }

    [Fact]
    public void NativeIntResultsBecomeFloatsOnAFloatPop()
    {
        var t = new World();
        uint l = t.Level(World.W0, 0);
        t.Host.Result = (NativeResultKind.Int, unchecked((uint)-7));
        t.Program(0, Cat(Op(0x58, 1), 0x3c));
        t.Run();
        Assert.Equal(X87.Bits(-7f), t.M.U32(l + LevelLayout.FloatAcc));
    }

    [Fact]
    public void TheNativeWrappersWritesAreTheInterpretersOwn()
    {
        // Script_CallNative: a group 6 (camera) native sets flag 0x20 unless 0x10 is set; Script_FinishNative pushes
        // integer 0 when the native has no finish handler. Both are the VM's writes, not the host's.
        var t = new World();
        uint l = t.Level(World.W0, 0);
        t.Program(0, Cat(Op(0x58, 0x6001), 0x3c));
        t.Run();
        Assert.Equal(0x20, t.M.U16(World.W0 + WorkerLayout.Flags2));
        Assert.Equal(X87.Bits(0f), t.M.U32(l + LevelLayout.FloatAcc));

        var u = new World();
        u.M.W16(World.W0 + WorkerLayout.Flags2, 0x10);
        u.Program(0, Cat(Op(0x58, 0x6002), 0x3c));
        u.Run();
        Assert.Equal(0x10, u.M.U16(World.W0 + WorkerLayout.Flags2));

        var v = new World();
        v.Program(0, Cat(Op(0x58, 0x1001), 0x3c));
        v.Run();
        Assert.Equal(0, v.M.U16(World.W0 + WorkerLayout.Flags2));
    }

    [Fact]
    public void X87NanOperandsFollowTheLargerSignificand()
    {
        // two quiet NaNs: the larger significand wins whichever comes first (ffx-bridge's nans_follow_the_x87)
        Assert.Equal(0xffc00002u, X87.Binary(0x7fc00001, 0xffc00002, '+'));
        Assert.Equal(0xffc00002u, X87.Binary(0xffc00002, 0x7fc00001, '+'));
        // a tie: the positive one
        Assert.Equal(0x7fc00003u, X87.Binary(0xffc00003, 0x7fc00003, '*'));
        // one NaN, signalling: it propagates quieted
        Assert.Equal(0x7fc00001u, X87.Binary(X87.One, 0x7f800001, '-'));
        Assert.Equal(0x7fc00001u, X87.ThroughX87(0x7f800001));
        // an invalid operation gives the default NaN
        Assert.Equal(X87.DefaultNan, X87.Binary(0x7f800000, 0x7f800000, '-'));
        Assert.Equal(X87.DefaultNan, X87.Binary(0, 0, '/'));
        // negation keeps the NaN's sign
        Assert.Equal(0x7fc00001u, X87.Negate(0x7fc00001));
        Assert.Equal(X87.Bits(-2.5f), X87.Negate(X87.Bits(2.5f)));
    }

    [Fact]
    public void X87ComparisonsAndConversions()
    {
        uint nan = X87.DefaultNan, one = X87.One;
        Assert.False(X87.FloatCompare(0x06, nan, nan));
        Assert.True(X87.FloatCompare(0x07, nan, one));
        Assert.True(X87.FloatCompare(0x0d, nan, one)); // <= inverted from >
        Assert.False(X87.FloatCompare(0x0a, nan, one));
        Assert.Equal(0x80000000u, X87.Ftol(nan));
        Assert.Equal(0x80000000u, X87.Ftol(X87.Bits(3e9f)));
        Assert.Equal(unchecked((uint)-2), X87.Ftol(X87.Bits(-2.9f)));
        Assert.Throws<AtelFaultException>(() => X87.IntBinary(0x17, 1, 0));
        Assert.Throws<AtelFaultException>(() => X87.IntBinary(0x18, 0x80000000, uint.MaxValue));
    }

    [Fact]
    public void F32StoresRoundANativesDoubleResultOnce()
    {
        // fstp m32 of an x87 value: 1 + 2^-30 is below half an f32 step and rounds to 1
        Assert.Equal(X87.One, X87.Store(1.0 + Math.Pow(2, -30)));
        // exactly half a step rounds to even
        Assert.Equal(X87.One, X87.Store(1.0 + Math.Pow(2, -24)));
        Assert.Equal(X87.Bits(1f + MathF.Pow(2, -22)), X87.Store(1.0 + 3 * Math.Pow(2, -24)));
        // a NaN keeps its sign and top payload bits
        double payload = BitConverter.Int64BitsToDouble(unchecked((long)0xfff8_0000_6000_0000UL));
        Assert.Equal(0xffc00003u, X87.Store(payload));
        // the sum the x87 rounds once at 53 bits (ffx-bridge's sums_round_once_per_operation_at_53_bits)
        uint x = X87.Bits(1f + MathF.Pow(2, -23)), y = X87.Bits(1f + MathF.Pow(2, -22));
        Assert.Equal(0u, X87.Binary(X87.Binary(x, x, '*'), y, '-'));
    }

    private static void FreeList(World t, uint w, params uint[] nodes)
    {
        uint prev = w + WorkerLayout.SignalFree;
        foreach (uint n in nodes)
        {
            t.M.W32(prev, n);
            t.M.W32(n + SignalLayout.Prev, prev);
            prev = n;
        }
        t.M.W32(prev, 0);
    }

    private static List<(uint Level, uint Kind, uint Entry)> Queue(World t, uint w)
    {
        var r = new List<(uint, uint, uint)>();
        uint n = t.M.U32(w + WorkerLayout.SignalQueue);
        uint prev = w + WorkerLayout.SignalQueue;
        while (n != 0)
        {
            Assert.Equal(prev, t.M.U32(n + SignalLayout.Prev));
            r.Add(((uint)(t.M.U8(n + SignalLayout.Level) & 0xf), t.M.U8(n + SignalLayout.Kind), t.M.U16(n + SignalLayout.Entry)));
            prev = n;
            n = t.M.U32(n);
        }
        return r;
    }

    [Fact]
    public void SignalsQueueByLevelWithRepliesLast()
    {
        var t = new World();
        FreeList(t, World.W1, 0x00600000, 0x00600020, 0x00600040, 0x00600060, 0x00600080);
        Assert.Equal(1u, t.Vm.RegisterMain(new AtelVm.Request(0, 1, 3, 4, 9)));
        Assert.Equal(1u, t.Vm.RegisterMain(new AtelVm.Request(0, 1, 0, 2, 10)));
        Assert.Equal(1u, t.Vm.RegisterMain(new AtelVm.Request(0, 1, 0, 5, 11)));
        Assert.Equal(1u, t.Vm.RegisterMain(new AtelVm.Request(0, 1, 1, 3, 12)));
        Assert.Equal(1u, t.Vm.RegisterMain(new AtelVm.Request(0, 1, 0, 3, 13)));
        // higher levels first, equal levels in arrival order, replies after every request
        Assert.Equal(new[] { (5u, 0u, 11u), (3u, 1u, 12u), (3u, 0u, 13u), (2u, 0u, 10u), (4u, 3u, 9u) }, Queue(t, World.W1));
        // the free list is empty: the next one fails and zeroes the error
        t.M.W32(AtelGlobals.Error, 0x55);
        Assert.Equal(0u, t.Vm.RegisterMain(new AtelVm.Request(0, 1, 0, 1, 14)));
        Assert.Equal(0u, t.M.U32(AtelGlobals.Error));
        // the same level (or tag) already queued refuses the "without" forms
        Assert.Equal(0u, t.Vm.RegisterWithoutSameLevel(new AtelVm.Request(0, 1, 0, 5, 20)));
        Assert.Equal(0u, t.Vm.RegisterWithoutSameTag(new AtelVm.Request(0, 1, 0, 1, 13)));
    }

    [Fact]
    public void DecodeSignalStartsTheHeadRequestAndCancelFreesBelow()
    {
        var t = new World();
        FreeList(t, World.W1, 0x00600000, 0x00600020, 0x00600040, 0x00600060);
        t.M.W32(World.Entries + 4 * 2, 0x90);
        t.M.W16(World.W1 + WorkerLayout.Flags, 2 | 4 | 8);
        t.Vm.RegisterMain(new AtelVm.Request(0, 1, 0, 2, 2));
        t.Vm.RegisterMain(new AtelVm.Request(0, 1, 0, 1, 2));
        t.Vm.DecodeSignal(1, -1);
        uint head = t.M.U32(World.W1 + WorkerLayout.SignalQueue);
        Assert.Equal(head, t.M.U32(World.W1 + WorkerLayout.SignalCurrent));
        Assert.Equal(2, t.M.U8(World.W1 + WorkerLayout.Level));
        Assert.Equal(2, t.M.U16(World.W1 + WorkerLayout.Entry));
        Assert.Equal(World.Code + 0x90, t.M.U32(t.Level(World.W1, 2) + LevelLayout.Pc));
        // running, seen: state 2, the new bit cleared
        Assert.Equal(0x22, t.M.U8(head + SignalLayout.Level));
        // cancelling above level 0 frees both requests (mode 0: the running one too)
        t.Vm.CancelSignals(World.W1, 0, 0);
        Assert.Empty(Queue(t, World.W1));
        Assert.Equal(0u, t.M.U32(World.W1 + WorkerLayout.SignalCurrent));
    }

    [Fact]
    public void WaitOnAReplyHoldsTheLevelUntilItArrives()
    {
        var t = new World();
        FreeList(t, World.W0, 0x00600000, 0x00600020);
        FreeList(t, World.W1, 0x00610000, 0x00610020);
        t.M.W32(World.Entries + 4 * 3, 0x90);
        t.Var(0, VarLayout.I32, 0);
        // REQSW 37: level 1, worker 1, entry 3; it waits for the reply, then stores the 1 it pushed
        t.Program(0, Cat(PushI(1), PushI(1), PushI(3), 0x37, Op(0x20, 0), 0x3c));
        t.Run();
        uint l = t.Level(World.W0, 0);
        Assert.Equal(1, t.M.U8(l + LevelLayout.State));
        long ran = t.Vm.Instructions;
        t.Run();
        Assert.Equal(ran, t.Vm.Instructions); // still waiting
        // worker 1 starts it: an REQSW gets its reply as soon as it starts
        t.M.W16(World.W1 + WorkerLayout.Flags, 2 | 4 | 8);
        t.Vm.DecodeSignal(1, -1);
        Assert.Single(Queue(t, World.W0));
        t.Run();
        Assert.Equal(0, t.M.U8(l + LevelLayout.State));
        Assert.Equal(1u, t.M.U32(World.W0 + WorkerLayout.Storage5));
        Assert.Empty(Queue(t, World.W0));
    }

    [Fact]
    public void SpeedBelowOneSkipsTheRunButKeepsTheRemainder()
    {
        var t = new World();
        t.M.W32(World.W0 + WorkerLayout.Speed, X87.Bits(0.5f));
        t.Program(0, Cat(PushI(1), 0x3c));
        Assert.Equal(0u, t.Run());
        Assert.Equal(0, t.Vm.Instructions);
        Assert.Equal(X87.Bits(0.5f), t.M.U32(World.W0 + WorkerLayout.SpeedAccumulator));
    }

    [Fact]
    public void WorkerOffsetsCountTheFiveClasses()
    {
        // 3 actors: 1 full, then one each of 0x558 and 0x2e8 (with 0x5b8 none); beyond them 0x30 workers
        Assert.Equal(0u, AtelVm.WorkerOffset(0, 3, 0, 1, 1));
        Assert.Equal(0xb58u, AtelVm.WorkerOffset(1, 3, 0, 1, 1));
        Assert.Equal(0xb58u + 0x558, AtelVm.WorkerOffset(2, 3, 0, 1, 1));
        Assert.Equal(0xb58u + 0x558 + 0x2e8, AtelVm.WorkerOffset(3, 3, 0, 1, 1));
        Assert.Equal(0xb58u + 0x558 + 0x2e8 + 0x30, AtelVm.WorkerOffset(4, 3, 0, 1, 1));
        Assert.Equal(1u, AtelVm.LevelIndex(5, 7));
        Assert.Equal(8u, AtelVm.LevelIndex(0, 12));
    }

    [Fact]
    public void MemoryNeverInventsAByteAndTracksWrites()
    {
        var m = new AtelMemory();
        var e = Assert.Throws<MissingMemoryException>(() => m.U32(0x1234));
        Assert.Equal(0x1234u, e.Address);
        m.Load(0x1200, new byte[AtelMemory.LineSize * 2]);
        Assert.Empty(m.DirtyLines);
        m.W32(0x123e, 0xdeadbeef); // across two lines
        Assert.Equal(0xdeadbeefu, m.U32(0x123e));
        Assert.Equal(new[] { 0x1200u, 0x1240u }, new SortedSet<uint>(m.DirtyLines));
    }

    [Fact]
    public void APlantedMismatchFlipsOneAdd()
    {
        var t = new World();
        t.Var(0, VarLayout.I32, 0);
        t.Vm.PlantAt = 0;
        t.Program(0, Cat(PushI(2), PushI(3), 0x14, Op(0x20, 0), 0x3c));
        t.Run();
        Assert.Equal(4u, t.M.U32(World.W0 + WorkerLayout.Storage5));
        Assert.NotNull(t.Vm.Planted);
        Assert.Equal(-1, t.Vm.PlantAt);
    }

    [Fact]
    public void APlantedCompareTurnsTheJumpThatReadsIt()
    {
        var t = new World();
        t.M.W32(World.Header + HeaderLayout.Labels, 0x600);
        t.M.W32(World.Block + 0x600 + 4, 0x40);
        t.Var(0, VarLayout.I32, 0);
        // 2 == 3 is false, so the jump-if-true (0x56) to label 1 is not taken and 9 is stored; the planted flip makes
        // the compare true, the jump is taken and label 1 stores 5
        t.Vm.PlantAt = 0;
        t.Program(0, Cat(PushI(2), PushI(3), 0x06, Op(0x56, 1), PushI(9), Op(0x20, 0), 0x3c));
        t.M.WriteBytes(World.Code + 0x40, Cat(PushI(5), Op(0x20, 0), 0x3c));
        t.Run();
        Assert.Equal(5u, t.M.U32(World.W0 + WorkerLayout.Storage5));
        Assert.Contains("op 06", t.Vm.Planted);
        Assert.Equal(-1, t.Vm.PlantAt);
    }

    [Fact]
    public void LogicBitwiseShiftsAndBitTests()
    {
        var t = new World();
        for (uint i = 0; i < 12; i++) t.Var(i, VarLayout.I32, i * 4);
        // 01 or, 02 and, 03 |, 04 ^, 05 &, 10 bit set, 11 bit clear, 12 <<, 13 >> (arith), 19 !, 1c ~, 15 -, 17 /, 18 %
        t.Program(0, Cat(
            PushI(0), PushI(5), 0x01, Op(0x20, 0),           // 0 || 5 = 1
            PushI(3), PushI(0), 0x02, Op(0x20, 1),           // 3 && 0 = 0
            PushI(0x55), PushI(0x0f), 0x03, Op(0x20, 2),     // 0x5f
            PushI(0x55), PushI(0x0f), 0x04, Op(0x20, 3),     // 0x5a
            PushI(0x55), PushI(0x0f), 0x05, Op(0x20, 4),     // 0x05
            PushI(0x10), PushI(4), 0x10, Op(0x20, 5),        // bit 4 of 0x10 set -> 1
            PushI(0x10), PushI(3), 0x11, Op(0x20, 6),        // bit 3 of 0x10 clear -> 1
            PushI(1), PushI(35), 0x12, Op(0x20, 7),          // 1 << (35 & 31) = 8
            PushI(-8), PushI(33), 0x13, Op(0x20, 8),         // -8 >> (33 & 31) = -4
            PushI(0), 0x19, Op(0x20, 9),                     // !0 = 1
            PushI(5), 0x1c, Op(0x20, 10),                    // ~5 = -6
            PushI(-7), PushI(2), 0x18, Op(0x20, 11),         // -7 % 2 = -1
            0x3c));
        t.Run();
        uint S(uint i) => t.M.U32(World.W0 + WorkerLayout.Storage5 + i * 4);
        Assert.Equal(1u, S(0));
        Assert.Equal(0u, S(1));
        Assert.Equal(0x5fu, S(2));
        Assert.Equal(0x5au, S(3));
        Assert.Equal(0x05u, S(4));
        Assert.Equal(1u, S(5));
        Assert.Equal(1u, S(6));
        Assert.Equal(8u, S(7));
        Assert.Equal(unchecked((uint)-4), S(8));
        Assert.Equal(1u, S(9));
        Assert.Equal(unchecked((uint)~5), S(10));
        Assert.Equal(unchecked((uint)-1), S(11));

        // 15 sub, 17 div, and NOPs (00, 1d, 1e, 76)
        var u = new World();
        u.Var(0, VarLayout.I32, 0);
        u.Var(1, VarLayout.I32, 4);
        u.Program(0, Cat(0x00, 0x1d, 0x1e, 0x76, PushI(10), PushI(3), 0x15, Op(0x20, 0), PushI(-7), PushI(2), 0x17, Op(0x20, 1), 0x3c));
        u.Run();
        Assert.Equal(7u, u.M.U32(World.W0 + WorkerLayout.Storage5));
        Assert.Equal(unchecked((uint)-3), u.M.U32(World.W0 + WorkerLayout.Storage5 + 4));
    }

    [Fact]
    public void SignedUnsignedAndFloatComparisonsAndFloatOps()
    {
        // All integer comparisons 06..0f comparing 1 vs -1 (0xffffffff)
        var expectInt = new (byte Op, bool Res)[]
        {
            (0x06, false), (0x07, true),
            (0x08, false), (0x09, true),   // unsigned: 1 > umax (F), 1 < umax (T)
            (0x0a, true),  (0x0b, false),  // signed:   1 > -1 (T),   1 < -1 (F)
            (0x0c, false), (0x0d, true),   // unsigned: 1 >= umax (F), 1 <= umax (T)
            (0x0e, true),  (0x0f, false),  // signed:   1 >= -1 (T),   1 <= -1 (F)
        };
        foreach (var (op, res) in expectInt)
            Assert.Equal(res, X87.IntCompare(op, 1u, uint.MaxValue));

        // All float comparisons 06..0f with NaN (x87 inverted tests: 07, 09, 0b, 0d, 0f are true)
        uint nan = X87.DefaultNan, one = X87.One;
        foreach (byte op in new byte[] { 0x06, 0x08, 0x0a, 0x0c, 0x0e })
            Assert.False(X87.FloatCompare(op, nan, one));
        foreach (byte op in new byte[] { 0x07, 0x09, 0x0b, 0x0d, 0x0f })
            Assert.True(X87.FloatCompare(op, nan, one));

        // Float arithmetic 14..17 and negate 1a through the VM, with mixed int/float promotion
        var t = new World();
        t.M.W32(World.Floats, X87.Bits(1.5f));
        t.M.W32(World.Floats + 4, X87.Bits(0.5f));
        t.Var(0, VarLayout.F32, 0);
        t.Var(1, VarLayout.F32, 4);
        t.Var(2, VarLayout.F32, 8);
        t.Var(3, VarLayout.F32, 12);
        t.Program(0, Cat(
            Op(0x2f, 0), PushI(2), 0x14, Op(0x20, 0),          // 1.5 + 2 = 3.5
            Op(0x2f, 0), Op(0x2f, 1), 0x15, Op(0x20, 1),       // 1.5 - 0.5 = 1.0
            Op(0x2f, 0), Op(0x2f, 1), 0x16, 0x1a, Op(0x20, 2), // -(1.5 * 0.5) = -0.75
            Op(0x2f, 0), Op(0x2f, 1), 0x17, Op(0x20, 3),       // 1.5 / 0.5 = 3.0
            0x3c));
        t.Run();
        Assert.Equal(X87.Bits(3.5f), t.M.U32(World.W0 + WorkerLayout.Storage5));
        Assert.Equal(X87.Bits(1.0f), t.M.U32(World.W0 + WorkerLayout.Storage5 + 4));
        Assert.Equal(X87.Bits(-0.75f), t.M.U32(World.W0 + WorkerLayout.Storage5 + 8));
        Assert.Equal(X87.Bits(3.0f), t.M.U32(World.W0 + WorkerLayout.Storage5 + 12));
    }

    [Fact]
    public void RegistersConstantsArraysAndAllStorageAreas()
    {
        var t = new World();
        const uint ints = World.Block + 0x400;
        t.M.W32(World.Header + HeaderLayout.Ints, ints - World.Block);
        t.M.W32(ints + 4, 0x12345678);
        t.M.W32(AtelGlobals.Constants + 8, 0x00abcdef);
        // Storage areas 0, 1, 2, 3 (no callback), 4, 6
        const uint s0 = 0x00700000, s1 = 0x00710000;
        t.M.W32(World.Ctrl + CtrlLayout.Storage0, s0);
        t.M.W32(World.Ctrl + CtrlLayout.Storage1, s1);
        t.M.W32(World.Header + HeaderLayout.Storage2, 0x700);
        t.M.W32(World.Header + HeaderLayout.Storage3, 0x740);
        t.M.W32(World.Header + HeaderLayout.Storage4, 0x780);
        t.M.W32(World.Block + BlockLayout.Storage6, 0x7c0);
        t.M.W16(s0 + 2, 0x1111);
        t.M.W16(s1 + 4, 0x2222);
        // Var 0: u16 array of 3 in storage 2 at 0 (does not collide with int regs 0..3 in storage 5)
        t.M.W32(World.VarTable, (VarLayout.U16 << 28) | (2u << 25) | 0u);
        t.M.W16(World.VarTable + VarLayout.Length, 3);
        // Var 1: i32 in storage 5 at 8 (results)
        t.Var(1, VarLayout.I32, 8);
        // Var 2: f32 in storage 4 at 0 (does not collide with int reg 3 at storage 5 + 12)
        t.M.W32(World.VarTable + 2 * VarLayout.Size, (VarLayout.F32 << 28) | (4u << 25) | 0u);
        t.M.W16(World.VarTable + 2 * VarLayout.Size + VarLayout.Length, 1);
        // Var 3: u16 in storage 0 at 2
        t.M.W32(World.VarTable + 3 * VarLayout.Size, (VarLayout.U16 << 28) | (0u << 25) | 2u);
        t.M.W16(World.VarTable + 3 * VarLayout.Size + VarLayout.Length, 1);

        // Exercises 1f, 22, 23, 24, 25, 26, 27, 28, 29, 2a, 2b, 2c, 2d, 59..74, 75
        t.M.W32(World.Floats, 0x7f800005); // sNaN to verify 26/6b quieting
        t.Program(0, Cat(
            // array store 23 (index 1 = 0x1234) and clamped 24 (index 99 -> clamped to 2, val 0x12345678 -> 0xffff)
            PushI(1), PushI(0x1234), Op(0x23, 0),
            PushI(99), Op(0x2d, 1), Op(0x24, 0),
            // 22 push elem 1, 2b dup, 14 add -> 0x2468, 2a pop A, 28 push A, 2c pop B, 29 push B
            PushI(1), Op(0x22, 0), 0x2b, 0x14, 0x2a, 0x28, 0x2c, 0x29,
            // 5a pop int reg 1, 68 push int reg 1, 1f push var 3 (storage 0 = 0x1111), 14 add
            0x5a, 0x68, Op(0x1f, 3), 0x14, Op(0x20, 1),
            // 25 pop float acc, 26 push float acc (quieted), 5f pop float reg 2, 6d push float reg 2
            Op(0x2f, 0), 0x25, 0x26, 0x5f, 0x6d, Op(0x20, 2),
            // 27 push var ref (index 2 of u16 var 0 -> loc + 4), 75 push global const 2, store in reg 3 (5c) and A (2a)
            PushI(2), Op(0x27, 0), 0x5c,
            Op(0x75, 2), 0x2a,
            0x3c));
        t.Run();
        Assert.Equal(0x1234, t.M.U16(World.Block + 0x700 + 2));
        Assert.Equal(0xffff, t.M.U16(World.Block + 0x700 + 4));
        Assert.Equal(0x2468u + 0x1111u, t.M.U32(World.W0 + WorkerLayout.Storage5 + 8));
        Assert.Equal(0x7fc00005u, t.M.U32(World.Block + 0x780));
        uint var0Loc = t.M.U32(World.VarTable);
        Assert.Equal(var0Loc + 4u, t.M.U32(World.W0 + WorkerLayout.Storage5 + 12));
        Assert.Equal(0x00abcdefu, t.M.U32(t.Level(World.W0, 0) + LevelLayout.A));

        // Direct checks of storage areas 1, 2, 3 (no callback & callback), 4, 6
        Assert.Equal(s1 + 4u, t.Vm.RealVarAddress(World.W0, (1u << 25) | 4u));
        Assert.Equal(World.Block + 0x700u + 8u, t.Vm.RealVarAddress(World.W0, (2u << 25) | 8u));
        Assert.Equal(World.Block + 0x740u + 8u, t.Vm.RealVarAddress(World.W0, (3u << 25) | 8u));
        Assert.Equal(World.Block + 0x780u + 8u, t.Vm.RealVarAddress(World.W0, (4u << 25) | 8u));
        Assert.Equal(World.Block + 0x7c0u + 8u, t.Vm.RealVarAddress(World.W0, (6u << 25) | 8u));
        Assert.Equal(0u, t.Vm.RealVarAddress(World.W0, (7u << 25) | 8u));
        t.M.W32(World.Ctrl + CtrlLayout.VarAddress, AtelCalls.BattleVarAddress);
        t.Vm.RealVarAddress(World.W0, (3u << 25) | 0x10u);
        Assert.Contains($"call {AtelCalls.BattleVarAddress:x8}/2", t.Host.Log);
    }

    [Fact]
    public void StackOverflowUnderflowAndErrorOpcodesZeroError()
    {
        var t = new World();
        uint s = World.W0 + WorkerLayout.Stack;
        for (int i = 0; i < StackLayout.Slots; i++) t.Vm.PushInt(s, (uint)i);
        Assert.Equal(StackLayout.Slots, t.M.I32(s + StackLayout.Depth));
        t.M.W32(AtelGlobals.Error, 0xaa);
        t.Vm.PushInt(s, 999); // overflow drops value and zeroes error
        Assert.Equal(StackLayout.Slots, t.M.I32(s + StackLayout.Depth));
        Assert.Equal(0u, t.M.U32(AtelGlobals.Error));

        // underflow returns 0 and zeroes error
        t.M.W32(s + StackLayout.Depth, 0);
        t.M.W32(AtelGlobals.Error, 0xbb);
        Assert.Equal(0u, t.Vm.PopInt(s));
        Assert.Equal(0u, t.M.U32(AtelGlobals.Error));

        // return 0x34 at depth 0 zeroes error and advances
        t.M.W32(AtelGlobals.Error, 0xcc);
        t.Program(0, Cat(0x34, 0x3c));
        t.Run();
        Assert.Equal(0u, t.M.U32(AtelGlobals.Error));
    }

    [Fact]
    public void ConditionalJumpsRequestsPartyWaitAndEnds()
    {
        var t = new World();
        t.M.W32(World.Header + HeaderLayout.Labels, 0x600);
        t.M.W32(World.Block + 0x600, 0x80);
        t.M.W32(World.Ctrl + CtrlLayout.ReqGate, 0x00881111);
        FreeList(t, World.W1, 0x00600000, 0x00600020, 0x00600040);
        // Bind party slot 0 -> character 2 -> worker 1
        t.M.W8(AtelGlobals.SaveInParty, 2);
        t.M.W32(World.W1 + WorkerLayout.BindPc, 2);
        t.Var(0, VarLayout.I32, 0);
        // Test 36 (REQ -> ReqHook called), 39 (party REQ), 77 (wait queued -> state 2), 57 (jz), 31 (jnz from A), 32 (jz from A), 55 (pop+jmp)
        t.Program(0, Cat(
            PushI(2), PushI(1), PushI(5), 0x36, // REQ level 2, to w1, entry 5 -> pushes 1
            Op(0x57, 0),                         // A = 1, jz not taken
            PushI(3), PushI(0), PushI(6), 0x39,  // party REQ level 3, slot 0 (w1), entry 6 -> pushes 1
            Op(0x20, 0),
            PushI(1), PushI(5), 0x77,            // wait on w1 entry 5 (queued -> state 2, stops)
            0x3c));
        t.Run();
        Assert.Equal(1u, t.M.U32(World.W0 + WorkerLayout.Storage5));
        Assert.Equal(2, t.M.U8(t.Level(World.W0, 0) + LevelLayout.State));
        Assert.Contains($"call {AtelCalls.ReqHook:x8}/4", t.Host.Log);
        // Still waiting while entry 5 is queued on W1
        long ran = t.Vm.Instructions;
        t.Run();
        Assert.Equal(ran, t.Vm.Instructions);
        // Cancel signals on W1 -> W0's wait state 2 clears and runs 3c
        t.Vm.CancelSignals(World.W1, 0, 0);
        t.Run();
        Assert.Equal(0, t.M.U8(t.Level(World.W0, 0) + LevelLayout.State));
        Assert.Equal(ran + 1, t.Vm.Instructions);

        // Test 3d (end cancelling above popped level), 3e (end with reset to entry 1), 54 (end cancelling above 0)
        var u = new World();
        u.M.W32(World.Entries + 4, 0x44); // entry 1 offset
        u.Program(0, Cat(0x3e));
        u.Run();
        Assert.Equal(World.Code + 0x44, u.M.U32(u.Level(World.W0, 0) + LevelLayout.Pc));

        // Test 3c with EndCallback set
        var v = new World();
        v.M.W32(World.Ctrl + CtrlLayout.EndCallback, 0x00882222);
        v.Program(0, Cat(0x3c));
        v.Run();
        Assert.Contains("call 00882222/2", v.Host.Log);
    }

    [Fact]
    public void Op79TriggerTableAndOp7aLineTable()
    {
        var t = new World();
        // Default trigger table for type 0 at AtelGlobals.TriggerDefaults(0)
        uint def = AtelGlobals.TriggerDefaults(0);
        for (uint i = 0; i < 8; i++) t.M.W16(def + i * 2, (ushort)(0x100 + i));
        uint varRef = (VarLayout.U16 << 28) | (5u << 25) | 0u; // storage 5 at 0
        // Op 79: pops value (c=0x77), index (b=9 -> clamped to 7), var (a=varRef)
        t.M.W32(World.Block + 0x400, varRef);
        t.M.W32(World.Header + HeaderLayout.Ints, 0x400);
        t.Program(0, Cat(Op(0x2d, 0), PushI(9), PushI(0x77), 0x79, 0x3c));
        t.Run();
        uint at = World.W0 + WorkerLayout.Storage5;
        Assert.Equal(at, t.M.U32(World.W0 + WorkerLayout.TriggerTable));
        Assert.Equal(0x100, t.M.U16(at));
        Assert.Equal(0x77, t.M.U16(at + 7 * 2));

        // Op 7a: small worker (type 5) with a line table at +0x2e4
        var s = new World();
        s.M.W8(World.Header, 5); // type 5 (small)
        const uint lineTbl = 0x00720000;
        s.M.W32(World.W0 + WorkerLayout.LineTable, lineTbl);
        for (uint j = 0; j < 8; j++) s.M.W16(lineTbl + j * 8, 0xffff);
        s.Var(0, VarLayout.I32, 0);
        s.Program(0, Cat(PushI(0x12), PushI(0x34), 0x7a, Op(0x20, 0), 0x3c));
        s.Run();
        Assert.Equal(1u, s.M.U32(World.W0 + WorkerLayout.Storage5));
        // last free slot is slot 7
        Assert.Equal(0x12, s.M.U16(lineTbl + 7 * 8));
        Assert.Equal(0x34, s.M.U16(lineTbl + 7 * 8 + 2));
        Assert.Equal(3, s.M.U8(lineTbl + 7 * 8 + 4));
    }

    [Fact]
    public void DebuggerBreakpointPausesOnceThenExecutesReplacedInstruction()
    {
        var t = new World();
        t.Var(0, VarLayout.I32, 0);
        // Original instruction at Code+0 was 0xae 0x07 0x00 (PushI 7); replaced byte 0 with 0x40
        t.Program(0, Cat(0x40, 0x07, 0x00, Op(0x20, 0), 0x3c));
        uint bp = World.Ctrl + CtrlLayout.Breakpoints;
        t.M.W32(bp, 0); // active (>= 0)
        t.M.W32(bp + 8, World.Code);
        t.M.W8(bp + 0xe, 0xae); // saved byte with operand bit 0x80
        t.M.W8(bp + 0xf, 0);    // not yet armed

        // First run: hits breakpoint, returns bit 0x8000, arms e+0xf, does not run PushI
        uint r1 = t.Run();
        Assert.NotEqual(0u, r1 & 0x8000u);
        Assert.Equal(1, t.M.U8(bp + 0xf));
        Assert.Equal(0, t.Vm.Instructions);

        // Second run: executes the replaced PushI(7), stores 7, ends
        t.Run();
        Assert.Equal(0, t.M.U8(bp + 0xf));
        Assert.Equal(7u, t.M.U32(World.W0 + WorkerLayout.Storage5));
    }
}
