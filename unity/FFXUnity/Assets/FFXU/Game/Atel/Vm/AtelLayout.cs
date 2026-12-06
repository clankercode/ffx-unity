// FFXU (lane C2, atel-vm): where the Atel VM keeps its state in the game's memory.
// The offsets and their meanings follow ffx-rust's `ffx-script` crate (`src/vm/mod.rs`, `src/vm/bridge.rs`,
// `src/vm/bridge/signal.rs`, `src/vm/bridge/run.rs`) and `docs/formats/script.md` ("The VM in memory"),
// MIT OR Apache-2.0 (see THIRD-PARTY-NOTICES.md). Addresses are FFX.exe's (image base 0x00400000), where the
// native core maps the game.
#nullable enable

namespace FFXU.Game.Atel.Vm
{
    /// <summary>Global variables and functions of the VM, as addresses in the game's memory.</summary>
    public static class AtelGlobals
    {
        /// <summary><c>g_ScriptContext</c>: the current ctrl work.</summary>
        public const uint Context = 0x01326b28;
        /// <summary><c>g_AtelCtrlWorks</c>: the seven ctrl works.</summary>
        public const uint CtrlWorks = 0x01325ba0;
        /// <summary><c>g_AtelError</c>: zeroed where the PS2 code reported a script error.</summary>
        public const uint Error = 0x013270d8;
        /// <summary><c>u16</c>: ctrl work number of <c>AtelGetBasicWork</c>'s cached worker.</summary>
        public const uint CacheCtrl = 0x013270dc;
        /// <summary><c>u16</c>: index of the cached worker.</summary>
        public const uint CacheIndex = 0x013270e0;
        /// <summary>The cached worker, 0 for none.</summary>
        public const uint CacheWork = 0x013270e4;
        /// <summary><c>g_ScriptRunMutex</c>: the lock <c>Script_Run</c> holds (created on first use; -1 before).</summary>
        public const uint RunMutex = 0x00c52740;
        /// <summary><c>g_GameSpeed</c> (<c>f32</c>): the factor on a worker's speed.</summary>
        public const uint GameSpeed = 0x01326bd8;
        /// <summary>The global integer constants of opcode <c>75</c>.</summary>
        public const uint Constants = 0x00c52704;
        /// <summary><c>g_SaveInParty</c>: the battle party's three characters, <c>0xff</c> none.</summary>
        public const uint SaveInParty = 0x011307e8;
        /// <summary><c>g_SaveScenario</c> (<c>u16</c>), the <c>REQ</c> debug hook's first argument.</summary>
        public const uint SaveScenario = 0x0112d67c;
        /// <summary><c>g_SaveData</c>: storage 0 of the event's ctrl work starts at <c>+0x1ec</c>.</summary>
        public const uint SaveData = 0x0112ca90;
        /// <summary>The trigger-entry default tables (<c>TkGetVibrateDefaultCurve</c>), by worker type.</summary>
        public static uint TriggerDefaults(uint kind) => kind switch
        {
            2 or 3 => 0x00c52ae8,
            5 => 0x00c52af8,
            6 => 0x00c52b08,
            _ => 0x00c52ad8,
        };
    }

    /// <summary>Game functions the interpreter calls (through <see cref="IAtelHost.Call"/>).</summary>
    public static class AtelCalls
    {
        public const uint MutexCreate = 0x006f2de0;
        public const uint MutexLock = 0x006f2ed0;
        public const uint MutexUnlock = 0x006f2f50;
        /// <summary><c>MsBattleCheck()</c>: whether a battle runs.</summary>
        public const uint MsBattleCheck = 0x00780c90;
        /// <summary><c>FUN_0067a9b0(scenario, entry, worker, level)</c>, which <c>REQ</c> calls first.</summary>
        public const uint ReqHook = 0x0067a9b0;
        /// <summary>Battle storage 3's address getter (ctrl work <c>+0x54</c>): pure.</summary>
        public const uint BattleVarAddress = 0x008756b0;
    }

    /// <summary>Ctrl work fields (one running script block, <c>0x238</c> bytes, seven of them).</summary>
    public static class CtrlLayout
    {
        public const uint Size = 0x238;
        public const int Count = 7;
        public const uint Flags = 0x00;
        public const uint Mode = 0x03;
        public const uint TopId = 0x0a;
        public const uint Actors = 0x0c;
        public const uint Workers = 0x10;
        public const uint Class5b8 = 0x14;
        public const uint Class558 = 0x16;
        public const uint Class2e8 = 0x18;
        public const uint Id = 0x1a;
        public const uint Work = 0x1c;
        /// <summary>The ends <c>3c</c>/<c>3e</c>'s callback, null in the game.</summary>
        public const uint EndCallback = 0x28;
        public const uint Storage0 = 0x2c;
        public const uint Storage1 = 0x30;
        public const uint Block = 0x48;
        public const uint VarAddress = 0x54;
        public const uint RunBegin = 0x58;
        public const uint RunEnd = 0x5c;
        /// <summary>The <c>REQ</c> forms' gate callback.</summary>
        public const uint ReqGate = 0x60;
        /// <summary>Four debugger breakpoint entries of <c>0x10</c> bytes.</summary>
        public const uint Breakpoints = 0x64;
        /// <summary>Header tables of battle ctrl works (<c>+0x1f8</c>, <c>+0x1fc</c>).</summary>
        public const uint HeaderBlocks = 0x1f8;
        public const uint HeaderSecond = 0x1fc;
    }

    /// <summary>Script block fields the VM reads (offsets from the block's start).</summary>
    public static class BlockLayout
    {
        public const uint CodeLength = 0x00;
        public const uint BlockLength = 0x10;
        public const uint Storage6 = 0x20;
        public const uint Code = 0x30;
        public const uint Workers = 0x34;
        public const uint Actors = 0x36;
        public const uint Headers = 0x38;
    }

    /// <summary>Worker header fields (offsets in it are relative to the block).</summary>
    public static class HeaderLayout
    {
        public const uint Vars = 0x14;
        public const uint Ints = 0x18;
        public const uint Floats = 0x1c;
        public const uint Entries = 0x20;
        public const uint Labels = 0x24;
        public const uint Storage2 = 0x28;
        public const uint Storage3 = 0x2c;
        public const uint Storage4 = 0x30;
    }

    /// <summary>Worker fields (offsets from the worker's start).</summary>
    public static class WorkerLayout
    {
        public const uint Header = 0x00;
        public const uint Block = 0x04;
        /// <summary><c>u16</c>: the last entry started.</summary>
        public const uint Entry = 0x2c;
        /// <summary><c>u16</c>: the worker's index in its ctrl work.</summary>
        public const uint Id = 0x2e;
        /// <summary><c>u8</c>: the level running.</summary>
        public const uint Level = 0x32;
        public const uint Flags = 0x34;
        public const uint Flags2 = 0x36;
        public const uint BindPc = 0x40;
        /// <summary>The worker's trigger-entry table (opcode <c>79</c>), null before.</summary>
        public const uint TriggerTable = 0x44;
        /// <summary>Storage 5 and the integer registers (four from here).</summary>
        public const uint Storage5 = 0x48;
        /// <summary>The ten float registers.</summary>
        public const uint FloatRegisters = 0x58;
        public const uint SignalQueue = 0x80;
        public const uint SignalFree = 0x88;
        public const uint SignalCurrent = 0x90;
        public const uint Speed = 0x94;
        public const uint SpeedAccumulator = 0x98;
        public const uint Stack = 0xc4;
        public const uint Levels = 0x12c;
        /// <summary><c>u16 × 3</c>: the header a request sent from level 0 carries.</summary>
        public const uint SignalHeader = 0x168;
        /// <summary>The line table of types 5 and 6 (opcode <c>7a</c>).</summary>
        public const uint LineTable = 0x2e4;
        public const uint PosSmall = 0x284;
        public const uint Pos = 0x558;
        /// <summary>Type 1 workers' move blocks, one per level.</summary>
        public const uint MoveBlocks = 0x5b8;

        /// <summary>Work sizes of the five classes, in layout order.</summary>
        public static readonly uint[] ClassSizes = { 0xb58, 0x558, 0x5b8, 0x2e8, 0x30 };
    }

    /// <summary>The value stack (at worker <c>+0xc4</c>): 19 tagged slots.</summary>
    public static class StackLayout
    {
        public const int Slots = 19;
        public const uint Depth = 0x00;
        public const uint Values = 0x04;
        public const uint Kinds = 0x54;
        public const byte Int = 1;
        public const byte Float = 2;
    }

    /// <summary>A level: one request priority's execution state, <c>0x4c</c> bytes from worker <c>+0x12c</c>.</summary>
    public static class LevelLayout
    {
        public const uint Size = 0x4c;
        /// <summary><c>u32 × 3</c>: the return offsets of opcode <c>33</c>.</summary>
        public const uint Returns = 0x00;
        /// <summary><c>u16 × 3</c>: the callee worker of each call.</summary>
        public const uint Callees = 0x10;
        public const uint Pc = 0x18;
        public const uint CallDepth = 0x1d;
        /// <summary><c>u8</c>: a native in progress (1 polling), cleared when an instruction completes.</summary>
        public const uint Native = 0x1e;
        public const uint State = 0x1f;
        public const uint A = 0x20;
        public const uint B = 0x24;
        public const uint FloatAcc = 0x28;
        /// <summary><c>u16</c> entry, worker and level the level waits on; the natives' argument block starts here.</summary>
        public const uint WaitEntry = 0x2c;
        public const uint WaitWorker = 0x2e;
        public const uint WaitLevel = 0x30;
        public const uint HeaderIndex = 0x3c;
        public const uint HeaderTable = 0x3e;
        public const uint HeaderCtrl = 0x40;
        public const uint Move = 0x44;
        public const uint Turn = 0x48;
    }

    /// <summary>Signal nodes: <c>0x18</c> bytes in the receiver's queue (<c>+0x80</c>) or free list (<c>+0x88</c>).</summary>
    public static class SignalLayout
    {
        public const uint Size = 0x18;
        public const uint Next = 0x00;
        public const uint Prev = 0x04;
        public const uint Entry = 0x08;
        public const uint From = 0x0a;
        public const uint To = 0x0c;
        /// <summary><c>u8</c>: bits 0-3 the level, 4-6 the state (1 queued, 2 running), 7 new.</summary>
        public const uint Level = 0x0e;
        /// <summary><c>u8</c>: 0 <c>REQ</c>, 1 <c>REQSW</c>, 2 <c>REQEW</c>, 3 reply.</summary>
        public const uint Kind = 0x0f;
        public const uint Header = 0x10;
    }

    /// <summary>Variable descriptors: 8 bytes each from the worker header's <c>+0x14</c>.</summary>
    public static class VarLayout
    {
        public const uint Size = 8;
        public const uint Length = 4;
        public const uint U8 = 0, I8 = 1, U16 = 2, I16 = 3, U32 = 4, I32 = 5, F32 = 6;

        public static uint Kind(uint word) => word >> 28;
        public static uint Storage(uint word) => (word >> 25) & 7;
        public static uint Offset(uint word) => word & 0x00ffffff;

        /// <summary>Bytes per element (<c>AtelGetValueIncValue</c>).</summary>
        public static uint ElementSize(uint kind) => kind switch
        {
            0 or 1 or 7 => 1,
            2 or 3 => 2,
            4 or 5 or 6 => 4,
            _ => 0,
        };

        /// <summary>An index clamped as the accessors do: negative to 0, past the end to <c>length - 1</c>.</summary>
        public static int ClampIndex(int index, ushort length)
        {
            int i = index < 0 ? 0 : index;
            return i >= length ? length - 1 : i;
        }
    }
}
