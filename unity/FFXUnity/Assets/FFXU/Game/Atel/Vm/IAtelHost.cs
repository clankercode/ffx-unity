// FFXU (lane C2, atel-vm): what the C# Atel VM asks of the world outside the interpreter.
#nullable enable

namespace FFXU.Game.Atel.Vm
{
    /// <summary>What a native's finish handler gave back: <c>Script_FinishNative</c> pushes it.</summary>
    public enum NativeResultKind : byte
    {
        /// <summary>No finish handler: the game pushes integer 0.</summary>
        None = 0,
        /// <summary>An integer handler's <c>EAX</c>.</summary>
        Int = 1,
        /// <summary>A float handler's <c>ST0</c>, stored as <c>f32</c> bits.</summary>
        Float = 2,
    }

    /// <summary>
    /// The seams of the interpreter: the game functions <c>Script_Run</c> calls (the run lock, <c>MsBattleCheck</c>,
    /// the ctrl work's callbacks, the <c>REQ</c> debug hook and gate, the battle storage-3 getter) and the native
    /// handlers (opcodes <c>35</c>/<c>58</c>: start once, poll until done, finish). Only the handlers are outside:
    /// <c>Script_CallNative</c>'s group-6 flag and <c>Script_FinishNative</c>'s push of the result are the VM's own
    /// writes. In slice 1 the calls are replayed from the native game's log (<see cref="AtelLogReplay"/>); tests give
    /// fakes.
    /// <para>The interpreter calls them in exactly the order ffx-rust's <c>Script_Run</c> does, so a log of the
    /// game's calls lines up with the C# VM's.</para>
    /// </summary>
    public interface IAtelHost
    {
        /// <summary>A cdecl call of the game function at <paramref name="addr"/> with <paramref name="count"/> words;
        /// its <c>EAX</c>.</summary>
        uint Call(uint addr, int count, uint a0 = 0, uint a1 = 0, uint a2 = 0, uint a3 = 0);

        /// <summary>Runs native <paramref name="id"/>'s start handler for worker <paramref name="w"/>
        /// (<paramref name="args"/> is the level's <c>+0x2c</c>, <paramref name="stack"/> the worker's stack).</summary>
        void NativeStart(uint id, uint w, uint args, uint stack);

        /// <summary>Polls it: bit 0 done, bit 1 do not yield, bit 2 run on.</summary>
        byte NativePoll(uint id, uint w, uint args);

        /// <summary>Runs its finish handler; what it gave back (the VM pushes it).</summary>
        (NativeResultKind Kind, uint Value) NativeFinish(uint id, uint w, uint args, uint stack);
    }
}
