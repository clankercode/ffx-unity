// FFXU (lane B29, message-text): the message windows as the game draws them (native/include/ffx_unity_classic.h).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>One message window's frame as the game animates it (<c>ffxu_message_windows</c>).</summary>
    public struct MessageWindowFrame
    {
        /// <summary>Its TO window record is in use, so <see cref="Openness"/> is the game's own.</summary>
        public bool Known;
        /// <summary>An Al Bhed window: the game translates each letter the player doesn't know.</summary>
        public bool AlBhed;
        /// <summary>The TO window's kind: 0 grows from the left edge, 1 and 2 pop, 3..9 slide.</summary>
        public short Kind;
        /// <summary>1 opening, 2 open, 3 closing, 4 closed.</summary>
        public ushort State;
        /// <summary>How much of the window the game draws (0..1).</summary>
        public float Openness;
    }

    /// <summary>The message windows of one update and the Al Bhed letters in effect.</summary>
    public sealed class MessageWindows
    {
        public const int Count = 8;
        public uint Update;
        /// <summary>Bit n: the nth letter of the alphabet is known (the game's switch already applied).</summary>
        public uint AlBhedLetters;
        public bool AlBhedForced;
        public readonly MessageWindowFrame[] Frames = new MessageWindowFrame[Count];

        /// <summary>Decodes <c>ffxu_message_windows</c>' 108 bytes; false when they are short.</summary>
        public bool Parse(ReadOnlySpan<byte> b)
        {
            if (b.Length < Length) return false;
            Update = BitConverter.ToUInt32(b.Slice(0, 4));
            AlBhedLetters = BitConverter.ToUInt32(b.Slice(4, 4));
            AlBhedForced = b[8] != 0;
            for (int i = 0; i < Count; i++)
            {
                var w = b.Slice(12 + 12 * i, 12);
                Frames[i] = new MessageWindowFrame
                {
                    Known = w[0] != 0,
                    AlBhed = w[1] != 0,
                    Kind = BitConverter.ToInt16(w.Slice(2, 2)),
                    State = BitConverter.ToUInt16(w.Slice(4, 2)),
                    Openness = BitConverter.ToSingle(w.Slice(8, 4)),
                };
            }
            return true;
        }

        public const int Length = 12 + 12 * Count;
    }

    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_message_windows(IntPtr g, uint update, [Out] byte[] buf, uint cap);

        private readonly byte[] _windowBytes = new byte[FFXU.Interop.MessageWindows.Length];

        /// <summary>
        /// Fills <paramref name="into"/> with the held snapshot's message windows; false when <paramref name="update"/>
        /// is not the held one or the library has no such export (an older plug-in).
        /// </summary>
        public bool ReadMessageWindows(uint update, MessageWindows into)
        {
            if (_game == IntPtr.Zero || _noMessageWindows) return false;
            int n;
            try { n = ffxu_message_windows(_game, update, _windowBytes, (uint)_windowBytes.Length); }
            catch (EntryPointNotFoundException) { _noMessageWindows = true; return false; }
            return n == _windowBytes.Length && into.Parse(_windowBytes);
        }

        private bool _noMessageWindows;
    }
}
