// FFXU (lane C2, atel-vm): what the C# Atel VM asks of the world outside the interpreter.
#nullable enable

namespace FFXU.Game.Atel.Vm
{
    /// <summary>
    /// The seams of the interpreter: the game functions <c>Script_Run</c> calls (the run lock, <c>MsBattleCheck</c>,
    /// the ctrl work's callbacks, the <c>REQ</c> debug hook and gate, the battle storage-3 getter) and the native
    /// functions (opcodes <c>35</c>/<c>58</c>: start once, poll until done, push the result). In slice 1 they are
    /// replayed from the native game's log (<see cref="AtelLogReplay"/>); tests give fakes.
    /// <para>The interpreter calls them in exactly the order ffx-rust's <c>Script_Run</c> does, so a log of the
    /// game's calls lines up with the C# VM's.</para>
    /// </summary>
    public interface IAtelHost
    {
        /// <summary>A cdecl call of the game function at <paramref name="addr"/> with <paramref name="count"/> words;
        /// its <c>EAX</c>.</summary>
        uint Call(uint addr, int count, uint a0 = 0, uint a1 = 0, uint a2 = 0, uint a3 = 0);

        /// <summary>Starts native <paramref name="id"/> for worker <paramref name="w"/> (<paramref name="args"/> is
        /// the level's <c>+0x2c</c>, <paramref name="stack"/> the worker's stack).</summary>
        void NativeStart(uint id, uint w, uint args, uint stack);

        /// <summary>Polls it: bit 0 done, bit 1 do not yield, bit 2 run on.</summary>
        byte NativePoll(uint id, uint w, uint args);

        /// <summary>Pushes its result onto <paramref name="stack"/>.</summary>
        void NativeFinish(uint id, uint w, uint args, uint stack);
    }
}
