using System;
using System.Reflection;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Compiles, without calling, the methods the first Escape runs that the warm-up's dry run cannot call (they
    /// pause the game, take the input or start the backdrop). Mono compiles a method on its first call; measured cold,
    /// those first calls cost about 1 ms on the open frame. <see cref="RuntimeMethodHandle.GetFunctionPointer"/>
    /// makes Mono compile the method (and, for a P/Invoke, its native wrapper) now, at boot.
    /// </summary>
    internal static class PcMenuJit
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly (Type type, string[] names)[] OpenPath =
        {
            (typeof(GameHost), new[] { "CapturePcMenu", "HoldPause" }),
            (typeof(GameInput), new[] { "SetPcCapture", "ReleaseHeld" }),
            (typeof(FfxGame), new[] { "SetPaused", "SetAudioPaused" }),
            (typeof(FfxGame).Assembly.GetType("FFXU.Interop.NativeMethods"), new[] { "ffxu_set_paused" }),
            (typeof(PcMenuCore), new[] { "Pause" }),
            (typeof(PcMenuBackdrop), new[] { "Start", "Stop", "Recapture" }),
            // B14's pre-menu save thumbnail is taken on the open edge (Ui.LateUpdate): compiled here, not changed.
            (typeof(Saves.SaveThumbnail), new[] { "Freeze" }),
        };

        private static bool _done;

        internal static void Prepare()
        {
            if (_done) return;
            _done = true;
            int compiled = 0;
            foreach (var (type, names) in OpenPath)
            {
                if (type == null) continue;
                foreach (var method in type.GetMethods(Any))
                    if (Array.IndexOf(names, method.Name) >= 0 && !method.IsAbstract && !method.ContainsGenericParameters)
                        compiled += Compile(method) ? 1 : 0;
            }
            compiled += Compile(typeof(AudioListener).GetProperty(nameof(AudioListener.pause))?.GetSetMethod()) ? 1 : 0;
            Debug.Log($"ffx pc-menu: {compiled} open-path methods precompiled");
        }

        private static bool Compile(MethodInfo method)
        {
            if (method == null) return false;
            try { method.MethodHandle.GetFunctionPointer(); return true; }
            catch (Exception) { return false; } // only a head start: a method left uncompiled compiles on its first call
        }
    }
}
