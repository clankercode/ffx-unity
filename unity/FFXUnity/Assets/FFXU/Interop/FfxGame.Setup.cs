#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;
using static FFXU.Interop.NativeMethods;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void SetupProgress(uint stage, ulong done, ulong total);

        [Serializable]
        public sealed class SetupCheck
        {
            public string archiveError = "", executableError = "", startupError = "", cacheError = "", cacheVolume = "", sha256 = "";
            public long availableBytes, fullBytes, onDemandBytes;
            public int archiveEntries, cacheFormat;
            public bool onDemand, full;
            /// <summary>Lane B166: one line on the cache's rig maps (stale/missing ones and how to rebuild).</summary>
            public string rigMaps = "";
            public bool rigMapsOk = true;
        }

        [Serializable]
        private sealed class SetupOpenResult { public string error = ""; }

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_game_check([MarshalAs(UnmanagedType.LPUTF8Str)] string game,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string cache, SetupProgress? progress, out NativeMethods.Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_setup_classic_open([MarshalAs(UnmanagedType.LPUTF8Str)] string game,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string cache, out NativeMethods.Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_setup_import_all([MarshalAs(UnmanagedType.LPUTF8Str)] string game,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string cache, SetupProgress? progress, out NativeMethods.Buffer result);

        // IL2CPP (lane B78) can only hand native code a static method marked [MonoPInvokeCallback]: an instance
        // delegate (SetupWorkProgress.Report) is refused there. The native call runs the callback before it returns,
        // so one static thunk forwards to the caller's delegate; the lock keeps two setup calls from sharing it.
        private static readonly object ProgressGate = new object();
        private static SetupProgress? _progressTarget;
        private static readonly SetupProgress ProgressThunk = ForwardProgress;

        [AOT.MonoPInvokeCallback(typeof(SetupProgress))]
        private static void ForwardProgress(uint stage, ulong done, ulong total) => _progressTarget?.Invoke(stage, done, total);

        private static T WithProgress<T>(SetupProgress? progress, Func<SetupProgress?, T> call)
        {
            if (progress == null) return call(null);
            lock (ProgressGate)
            {
                _progressTarget = progress;
                try { return call(ProgressThunk); }
                finally { _progressTarget = null; }
            }
        }

        public static void ImportClassicForSetup(string game, string cache, SetupProgress progress)
        {
            string error = WithProgress(progress, thunk =>
                SetupJson<SetupOpenResult>(ffxu_setup_import_all(game, cache, thunk, out var result), result)).error;
            if (error.Length > 0) throw new System.IO.IOException(error);
        }

        // No live Game handle. These calls and JsonUtility.FromJson can run on a worker.
        public static SetupCheck CheckInstallation(string game, string cache, SetupProgress? progress = null) =>
            WithProgress(progress, thunk => SetupJson<SetupCheck>(ffxu_game_check(game, cache, thunk, out var result), result));

        public static string OpenClassicForSetup(string game, string cache) =>
            SetupJson<SetupOpenResult>(ffxu_setup_classic_open(game, cache, out var result), result).error;

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_classic_progress(out ulong requested, out ulong finished, out ulong bytes);

        public static (ulong Requested, ulong Finished, ulong OutputBytes) ClassicProgress()
        {
            ffxu_classic_progress(out var requested, out var finished, out var bytes);
            return (requested, finished, bytes);
        }

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_classic_recent(out NativeMethods.Buffer result);

        /// <summary>
        /// The classic importer's latest imports (at most 256, oldest first) as JSON rows
        /// <c>{"seq","kind","name","state"}</c>; "[]" before the archive is open. Any thread.
        /// </summary>
        public static string ClassicRecentJson()
        {
            var bytes = Bytes(ffxu_classic_recent(out var result), result);
            return bytes.Length == 0 ? "[]" : Encoding.UTF8.GetString(bytes);
        }

        private static T SetupJson<T>(int status, NativeMethods.Buffer result)
        {
            var bytes = Bytes(status, result);
            if (bytes.Length == 0) throw new InvalidOperationException("The native setup plug-in returned no result.");
            return Parse<T>(Encoding.UTF8.GetString(bytes));
        }
    }
}
