using System;
using FFXU.Runtime.Saves;

namespace FFXU.Tests.EditMode
{
    /// <summary>Made-up saves for the save tests (lane B14): random bytes of the right size that pass the game's own
    /// check (<see cref="SaveLibrary.IsGood"/>), so they are treated as good copies.</summary>
    internal static class TestSaves
    {
        internal static byte[] Good(int seed)
        {
            var bytes = new byte[SaveLibrary.SaveSize];
            new Random(seed).NextBytes(bytes);
            const int word = 0x64f4;
            Array.Clear(bytes, word, 4);
            ushort crc = SaveLibrary.Crc(bytes, 0x40, 0x64b8);
            bytes[0x1a] = (byte)crc; bytes[0x1b] = (byte)(crc >> 8);
            bytes[word] = (byte)crc; bytes[word + 1] = (byte)(crc >> 8);
            return bytes;
        }
    }
}
