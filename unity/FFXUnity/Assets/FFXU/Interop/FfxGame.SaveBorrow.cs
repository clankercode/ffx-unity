#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>Lane B601 (mp-save-borrow): the player's save during a shared battle
    /// (<c>docs/multiplayer-save-borrow.md</c>). The native side guards every save writer and gives the player's own
    /// block back at every end by itself; nothing here can lift the guard.</summary>
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_save_borrow_state(IntPtr game);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_take_save_borrow_events(IntPtr game, [Out] byte[] text, uint cap);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_request_save_borrow(IntPtr game, byte[] block, uint len, uint keep);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_save_borrow_commanded(IntPtr game, uint characters);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_request_save_abort(IntPtr game);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_request_save_restore(IntPtr game, uint gil, uint[]? items, uint count, uint[]? ap);

        /// <summary>Whether the live save block is another player's: every save writer is refused.</summary>
        public bool SaveBorrowed => ffxu_save_borrow_state(_game) == 1;

        /// <summary>Asks for <paramref name="block"/> (exactly <see cref="SaveBorrow.BlockSize"/> bytes) as the live
        /// save block from the next frame boundary. The outcome is in <see cref="RequestResults"/> ("save borrow: ..."
        /// or "err save borrow ...") and in <see cref="TakeSaveBorrowEvents"/>. Wait for <see cref="SaveBorrowed"/>
        /// before asking for a battle or a battle party: such a request can overtake this one. False with the reason in
        /// <paramref name="error"/> when it was not queued.</summary>
        public bool RequestSaveBorrow(byte[]? block, SaveBorrowKeep keep, out string? error)
        {
            error = SaveBorrow.CheckBlock(block);
            if (error != null) return false;
            return Asked(ffxu_request_save_borrow(_game, block!, (uint)block!.Length, (uint)keep), out error);
        }

        /// <summary>Tells the native side which characters this player commands (bit 0 Tidus .. bit 6 Rikku; calls add
        /// up): their AP are the player's after a win. A player who commanded nobody gets no spoils. Queued behind the
        /// requests made before it, so it may follow <see cref="RequestSaveBorrow"/> at once. False when it was not
        /// queued; that nothing is borrowed is in <see cref="RequestResults"/> ("err save commanded refused: ...").</summary>
        public bool SaveBorrowCommanded(int characters) =>
            ffxu_save_borrow_commanded(_game, (uint)(characters & 0x7f)) == 1;

        /// <summary>Asks for the player's own block back without spoils: at the next boundary, or once a running battle
        /// is over and every game menu is closed (saves stay refused until then). For a lost connection, or a mod switched off or reloaded.
        /// After the battle's end it changes nothing: the block goes back by itself, with what was won.</summary>
        public bool RequestSaveAbort() => ffxu_request_save_abort(_game) == 1;

        /// <summary>As <see cref="RequestSaveAbort"/>, and pays <paramref name="spoils"/> instead of what the native
        /// side measured.</summary>
        public bool RequestSaveRestore(SaveSpoils? spoils, out string? error)
        {
            spoils ??= new SaveSpoils();
            error = SaveBorrow.CheckSpoils(spoils);
            if (error != null) return false;
            var items = SaveBorrow.ItemWords(spoils);
            return Asked(ffxu_request_save_restore(_game, spoils.Gil, items, (uint)(items.Length / 2), spoils.Ap), out error);
        }

        /// <summary>What happened since the last call, as a JSON array for <see cref="SaveBorrowState.Take"/>. 0
        /// nothing, the text's length, or -2 when <paramref name="text"/> is too small (the events are kept).</summary>
        public int TakeSaveBorrowEvents(byte[] text) => ffxu_take_save_borrow_events(_game, text, (uint)text.Length);

        private bool Asked(int answer, out string? error)
        {
            error = answer == 1 ? null : LastError;
            return answer == 1;
        }
    }
}
