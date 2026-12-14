#if UNITY_EDITOR
#nullable enable
using System;
using System.Globalization;
using FFXU.Interop;
using UnityEditor;
using UnityEngine;

namespace FFXU.Runtime
{
    public sealed partial class GameHost
    {
        private void SuspendEditorGame()
        {
            Started = false; // No Update/OnApplicationFocus native calls after detaching.
            _audio?.Detach();
            if (Game is not { } game || game.EditorHandle == IntPtr.Zero) return;
            _input.ReleaseHeld(game);
            for (int slot = 0; slot < 4; slot++) game.PadRemoved(slot);
            _input = new GameInput();
            _captors.Clear();
            _autoInput.Clear(); // lane B322 review: no hold outlives the game it was taken for
            game.SetFocus(false);
            game.DetachEditorHandle();
            Game = null;
        }

        [InitializeOnLoad]
        private static class EditorGameSession
        {
            private const string HandleKey = "FFXU.NativeGameHandle";
            private const string DirectoryKey = "FFXU.NativeGameDirectory";

            static EditorGameSession()
            {
                AssemblyReloadEvents.beforeAssemblyReload += Suspend;
                EditorApplication.playModeStateChanged += state =>
                {
                    if (state == PlayModeStateChange.ExitingPlayMode) Suspend();
                };
                EditorApplication.quitting += Quit;
            }

            public static void Remember(IntPtr handle, string directory)
            {
                SessionState.SetString(DirectoryKey, directory);
                SessionState.SetString(HandleKey, handle.ToInt64().ToString("X", CultureInfo.InvariantCulture));
            }

            public static bool TryGet(out IntPtr handle, out string directory)
            {
                directory = SessionState.GetString(DirectoryKey, "");
                bool parsed = long.TryParse(SessionState.GetString(HandleKey, ""), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out long address);
                handle = parsed ? new IntPtr(address) : IntPtr.Zero;
                return handle != IntPtr.Zero;
            }

            private static void Suspend()
            {
                if (Instance != null) Instance.SuspendEditorGame();
            }

            private static void Quit()
            {
                Suspend();
                if (!TryGet(out var handle, out _)) return;
                try
                {
                    var game = FfxGame.AttachEditorHandle(handle);
                    if (!game.Stop())
                        Debug.LogError("ffx: native shutdown timed out; a thread may remain until process exit.");
                    game.Dispose();
                    SessionState.EraseString(HandleKey);
                    SessionState.EraseString(DirectoryKey);
                }
                catch (Exception e) { Debug.LogError($"ffx: could not stop the native editor session: {e.Message}"); }
            }
        }
    }
}
#endif
