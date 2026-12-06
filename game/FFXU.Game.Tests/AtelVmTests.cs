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
}
