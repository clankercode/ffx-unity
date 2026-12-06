#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace FFXU.Runtime.Saves
{
    /// <summary>
    /// Locks that hold across processes (the owner, 2026-12-06: two FFXU games on one save folder both copied the same
    /// autosave, and one copy failed on a slot the other had just taken). <see cref="SaveLibrary"/>'s own
    /// <c>lock</c> serializes one process only; these are kernel locks (<c>flock</c> on Linux and macOS), so the
    /// kernel drops them when a game stops or crashes and no stale lock is ever left behind. On Windows the file is
    /// opened with <see cref="FileShare.None"/>, which the system enforces between processes too (Mono on Linux
    /// checks sharing within one process only, hence <c>flock</c> there).
    ///
    /// The lock files live in <c>&lt;data&gt;/locks/</c>, beside the books (never inside a book: the game and the
    /// save list only look at <c>ffx_NNN</c> names, but a book should hold saves only).
    /// </summary>
    public static class SaveLocks
    {
        public const string Folder = "locks";

        /// <summary>An exclusive lock on <c>&lt;data&gt;/locks/&lt;name&gt;.lock</c>, waiting up to
        /// <paramref name="timeout"/> for another process (or another thread of this one) to let go. Null when another
        /// holder keeps it past <paramref name="timeout"/>. When the lock file itself cannot be created or opened
        /// (read-only folder, unsupported filesystem), returns a no-op handle immediately rather than stalling saves.
        /// Dispose to let go.</summary>
        public static IDisposable? Take(string data, string name, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            for (;;)
            {
                var held = TryTake(data, name, out bool unavailable);
                if (held != null) return held;
                if (unavailable)
                {
                    if (Interlocked.Exchange(ref _warnedUnavailable, 1) == 0)
                        UnityEngine.Debug.LogWarning($"ffx: saves: could not open lock '{name}' under '{data}'; continuing without cross-process lock");
                    return NoOp.Instance;
                }
                if (DateTime.UtcNow >= deadline) return null;
                Thread.Sleep(10);
            }
        }

        private static int _warnedUnavailable;

        /// <summary>The lock if it is free now, else null (never waits).</summary>
        public static IDisposable? TryTake(string data, string name) => TryTake(data, name, out _);

        private static IDisposable? TryTake(string data, string name, out bool unavailable)
        {
            unavailable = false;
            string folder = Path.Combine(Path.GetFullPath(data), Folder);
            try
            {
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, name + ".lock");
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                {
                    try { return Unix.TryTake(path, out unavailable); }
                    catch (DllNotFoundException) { }
                    catch (EntryPointNotFoundException) { }
                }
                // Windows (and anything else): the system refuses a second open while this one is held
                return new Held(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
            }
            catch (IOException e)
            {
                int code = e.HResult & 0xFFFF;
                // Windows ERROR_SHARING_VIOLATION (0x20) / ERROR_LOCK_VIOLATION (0x21) mean contention; other IO errors mean unavailable.
                unavailable = code != 0x20 && code != 0x21;
                return null;
            }
            catch (UnauthorizedAccessException) { unavailable = true; return null; }
        }

        /// <summary>The lock that says "a game runs on this data folder", held for the life of the process.</summary>
        private static IDisposable? _game;
        private static string? _gameData;

        /// <summary>
        /// Takes the data folder's "a game runs here" lock for the rest of this process. False when another process
        /// (another FFXU game, perhaps another build) already holds it: both would see and write the same saves and
        /// settings (the owner's double autosave copies, 2026-12-06). Calling again for the same folder is true.
        /// </summary>
        public static bool ClaimGame(string data)
        {
            string full = Path.GetFullPath(data);
            if (_game != null && _gameData == full) return true;
            var held = TryTake(full, "game", out bool unavailable);
            if (held == null) return unavailable;
            _game?.Dispose();
            _game = held; _gameData = full;
            return true;
        }

        /// <summary>
        /// Moves <paramref name="source"/> to <paramref name="target"/> only if no file is there: an
        /// <see cref="IOException"/> when one is, and nothing is ever replaced. On Linux this is <c>link</c> then
        /// <c>unlink</c>, which the kernel refuses atomically when the name exists (Mono's <c>File.Move</c> checks
        /// first and renames after, so a file written between the two would be replaced). Elsewhere, or on a file
        /// system without hard links, <c>File.Move</c>.
        /// </summary>
        public static void MoveNoClobber(string source, string target)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && Unix.Link(source, target)) return;
            File.Move(source, target);
        }

        private sealed class Held : IDisposable
        {
            private IDisposable? _inner;
            internal Held(IDisposable inner) => _inner = inner;
            public void Dispose() { Interlocked.Exchange(ref _inner, null)?.Dispose(); }
        }

        private sealed class NoOp : IDisposable
        {
            internal static readonly NoOp Instance = new();
            public void Dispose() { }
        }

        /// <summary><c>open</c> + <c>flock(LOCK_EX | LOCK_NB)</c> on a descriptor of our own (static P/Invokes,
        /// IL2CPP-safe). A flock belongs to the open file description, so two opens in one process exclude each other
        /// exactly as two processes do (what the tests use); closing the descriptor lets go.</summary>
        private static class Unix
        {
            private const int ORdWr = 2, OCreat = 0x40, OCloexec = 0x80000, LockEx = 2, LockNb = 4;
            private const int EIntr = 4, EAgain = 11, EExist = 17;
            [DllImport("libc.so.6", EntryPoint = "open", SetLastError = true)]
            private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, int mode);
            [DllImport("libc.so.6", EntryPoint = "flock", SetLastError = true)]
            private static extern int flock(int fd, int operation);
            [DllImport("libc.so.6", EntryPoint = "close", SetLastError = true)]
            private static extern int close(int fd);
            [DllImport("libc.so.6", EntryPoint = "link", SetLastError = true)]
            private static extern int link([MarshalAs(UnmanagedType.LPUTF8Str)] string from,
                [MarshalAs(UnmanagedType.LPUTF8Str)] string to);
            [DllImport("libc.so.6", EntryPoint = "unlink", SetLastError = true)]
            private static extern int unlink([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

            /// <summary>True when moved; false when hard links don't work here (the caller falls back). Throws when
            /// the target exists.</summary>
            internal static bool Link(string source, string target)
            {
                try
                {
                    if (link(source, target) != 0)
                    {
                        if (Marshal.GetLastWin32Error() == EExist)
                            throw new IOException($"The file '{target}' already exists.");
                        return false;
                    }
                }
                catch (DllNotFoundException) { return false; }
                catch (EntryPointNotFoundException) { return false; }
                unlink(source);
                return true;
            }

            internal static IDisposable? TryTake(string path, out bool unavailable)
            {
                unavailable = false;
                int fd = open(path, ORdWr | OCreat | OCloexec, 420 /* 0644 */);
                if (fd < 0) { unavailable = true; return null; }
                for (int tries = 0; tries < 4; tries++)
                {
                    if (flock(fd, LockEx | LockNb) == 0) return new Held(new Descriptor(fd));
                    int err = Marshal.GetLastWin32Error();
                    if (err == EIntr) continue;
                    close(fd);
                    unavailable = err != EAgain;
                    return null;
                }
                close(fd);
                return null;
            }

            private sealed class Descriptor : IDisposable
            {
                private readonly int _fd;
                internal Descriptor(int fd) => _fd = fd;
                public void Dispose() => close(_fd);
            }
        }
    }
}
