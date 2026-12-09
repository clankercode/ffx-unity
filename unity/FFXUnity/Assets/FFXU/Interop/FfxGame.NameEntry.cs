#nullable enable
using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace FFXU.Interop
{
    [Serializable]
    public sealed class NameEntryPage
    {
        public string label = "";
        public string[] chars = Array.Empty<string>();
    }

    /// <summary>
    /// Snapshot of an active native <c>MenuNameEntry</c> session waiting for input (state 4).
    /// Layout matches <c>native/include/ffx_unity_name_entry.h</c>.
    /// </summary>
    [Serializable]
    public sealed class NameEntrySession
    {
        public uint seq;
        /// <summary><c>0..=17</c> for character/aeon targets, <c>-1</c> for the airship password.</summary>
        public int target;
        public int max_chars = 8;
        public int max_bytes = 17;
        public string language = "us";
        public string prompt = "";
        public string default_name = "";
        public string current_name = "";
        public NameEntryPage[] pages = Array.Empty<NameEntryPage>();
    }

    /// <summary>One party member or aeon slot (<c>0..=17</c>) in <see cref="CharRenameCatalog"/>.</summary>
    [Serializable]
    public sealed class CharRenameEntry
    {
        public int target;
        public string current_name = "";
        public string default_name = "";
        public bool is_default = true;
        public bool in_party;
        public bool has_joined;
        public bool is_aeon;
    }

    /// <summary>
    /// Snapshot of all 18 character/aeon names and the active language's allowed key pages from
    /// <c>ffxu_char_rename_catalog</c> (<c>native/include/ffx_unity_name_entry.h</c>).
    /// </summary>
    [Serializable]
    public sealed class CharRenameCatalog
    {
        public uint seq;
        public bool save_valid;
        public string language = "us";
        public int max_chars = 8;
        public int max_bytes = 17;
        public NameEntryPage[] pages = Array.Empty<NameEntryPage>();
        public CharRenameEntry[] entries = Array.Empty<CharRenameEntry>();

        /// <summary>Builds a <see cref="NameEntrySession"/> for renaming <paramref name="entry"/> in the modal.</summary>
        public NameEntrySession ToSession(CharRenameEntry entry)
        {
            string kind = entry.is_aeon ? "aeon" : "party member";
            return new NameEntrySession
            {
                seq = seq != 0 ? seq : 1u,
                target = entry.target,
                max_chars = max_chars > 0 ? max_chars : 8,
                max_bytes = max_bytes > 0 ? max_bytes : 17,
                language = string.IsNullOrEmpty(language) ? "us" : language,
                prompt = $"Enter a new name for this {kind}.",
                default_name = entry.default_name ?? "",
                current_name = entry.current_name ?? "",
                pages = pages ?? Array.Empty<NameEntryPage>(),
            };
        }
    }

    // Name-entry and direct character/aeon rename bridge (native/include/ffx_unity_name_entry.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_name_entry_seq(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_name_entry_info(IntPtr g, out NativeMethods.Buffer result);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_name_entry_submit(
            IntPtr g,
            uint seq,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string nameUtf8,
            [Out] byte[] err,
            uint errCap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_char_rename_refresh(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_char_rename_seq(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_char_rename_catalog(IntPtr g, out NativeMethods.Buffer result);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_char_rename_apply(
            IntPtr g,
            int target,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string nameUtf8,
            [Out] byte[] err,
            uint errCap);

        /// <summary>
        /// Nonzero session sequence while the game's name-entry screen is open and waiting for input; 0 otherwise.
        /// Allocation-free and safe to poll every frame.
        /// </summary>
        public uint NameEntrySeq() => _game == IntPtr.Zero ? 0u : ffxu_name_entry_seq(_game);

        /// <summary>Fetches metadata for the currently open name-entry session, or null when inactive.</summary>
        public NameEntrySession? NameEntryInfo()
        {
            if (_game == IntPtr.Zero) return null;
            if (ffxu_name_entry_info(_game, out var buffer) != 1 || buffer.Ptr == IntPtr.Zero || buffer.Length == 0)
                return null;
            var bytes = new byte[buffer.Length];
            Marshal.Copy(buffer.Ptr, bytes, 0, bytes.Length);
            var json = Encoding.UTF8.GetString(bytes);
            return JsonUtility.FromJson<NameEntrySession>(json);
        }

        /// <summary>
        /// Validates and queues the chosen name for session <paramref name="seq"/> (refused when that session is
        /// no longer the open one) for commit through the game's <c>MenuNameEntry_Commit</c>.
        /// Returns false with <paramref name="error"/> populated when rejected.
        /// </summary>
        public bool SubmitNameEntry(uint seq, string name, out string error)
        {
            error = "";
            if (_game == IntPtr.Zero)
            {
                error = "game is not running";
                return false;
            }
            var buf = ArrayPool<byte>.Shared.Rent(512);
            try
            {
                buf[0] = 0;
                int result = ffxu_name_entry_submit(_game, seq, name ?? "", buf, (uint)buf.Length);
                if (result == 1) return true;
                int n = Array.IndexOf(buf, (byte)0);
                error = n > 0 ? Encoding.UTF8.GetString(buf, 0, n) : "Could not submit name.";
                return false;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buf);
            }
        }

        /// <summary>
        /// Queues a game-thread read of all 18 party/aeon names, defaults, join flags, and allowed key pages.
        /// Safe while paused (wakes the boundary for one update without resuming).
        /// </summary>
        public bool RefreshCharRenameCatalog()
        {
            if (_game == IntPtr.Zero) return false;
            try { return ffxu_char_rename_refresh(_game) == 1; }
            catch (EntryPointNotFoundException) { return false; }
        }

        /// <summary>Lock-free sequence of the latest completed character-rename catalog (0 if none yet).</summary>
        public uint CharRenameSeq()
        {
            if (_game == IntPtr.Zero) return 0u;
            try { return ffxu_char_rename_seq(_game); }
            catch (EntryPointNotFoundException) { return 0u; }
        }

        /// <summary>Fetches the latest completed 18-character rename catalog, or null when unavailable.</summary>
        public CharRenameCatalog? CharRenameCatalog()
        {
            if (_game == IntPtr.Zero) return null;
            try
            {
                if (ffxu_char_rename_catalog(_game, out var buffer) != 1 || buffer.Ptr == IntPtr.Zero || buffer.Length == 0)
                    return null;
                var bytes = new byte[buffer.Length];
                Marshal.Copy(buffer.Ptr, bytes, 0, bytes.Length);
                var json = Encoding.UTF8.GetString(bytes);
                return JsonUtility.FromJson<CharRenameCatalog>(json);
            }
            catch (EntryPointNotFoundException)
            {
                return null;
            }
        }

        /// <summary>
        /// Validates and applies a new name for character/aeon <paramref name="target"/> (<c>0..=17</c>).
        /// Blank text or the default name restores the character's default. Returns false with <paramref name="error"/>
        /// populated when rejected.
        /// </summary>
        public bool ApplyCharRename(int target, string name, out string error)
        {
            error = "";
            if (_game == IntPtr.Zero)
            {
                error = "game is not running";
                return false;
            }
            var buf = ArrayPool<byte>.Shared.Rent(512);
            try
            {
                buf[0] = 0;
                int result = ffxu_char_rename_apply(_game, target, name ?? "", buf, (uint)buf.Length);
                if (result == 1) return true;
                int n = Array.IndexOf(buf, (byte)0);
                error = n > 0 ? Encoding.UTF8.GetString(buf, 0, n) : "Could not rename character.";
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                error = "character rename requires an updated native library";
                return false;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buf);
            }
        }
    }
}
