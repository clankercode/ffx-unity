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
    /// <para>
    /// Lane B123: it compiles only the method named, not what that calls, so a callee added later (B81's sound hold,
    /// the backdrop's glass hand-over) was compiled on the first Escape again: the first open's own call and first tick
    /// took 0.7-1.0 and 0.4-0.5 ms against 0.3 and 0.02 warm. The open path's small types are now listed whole
    /// (<c>null</c>: every method they declare, nested types included), so code added to them is covered; only the big
    /// types (<see cref="GameHost"/>, <see cref="GameInput"/>, <see cref="FfxGame"/>) still name their methods.
    /// </para>
    /// </summary>
    internal static class PcMenuJit
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly (Type type, string[] names)[] OpenPath =
        {
            (typeof(GameHost), new[] { "CapturePcMenu", "HoldPause" }),
            (typeof(GameInput), new[] { "SetPcCapture", "ReleaseHeld" }),
            (typeof(FfxGame), new[] { "SetPaused", "SetAudioPaused" }),
            (typeof(FfxGame).Assembly.GetType("FFXU.Interop.NativeMethods"), new[] { "ffxu_set_paused", "ffxu_audio_set_paused_buses" }),
            (typeof(FfxuKeys), new[] { "BlockHeld" }),
            (typeof(PcMenuCore), null),
            (typeof(PcMenuBackdrop), null),
            (typeof(RoomMap.MapBackdrop), null),
            (typeof(AudioPause), null),
            (typeof(AudioPauseHolds), null),
            (typeof(PauseHolds), null),
            (typeof(PauseInfoView), null),
            // B14's pre-menu save thumbnail is taken on the open edge (Ui.LateUpdate): compiled here, not changed.
            (typeof(Saves.SaveThumbnail), new[] { "Freeze" }),
        };

        private static bool _done;

        internal static void Prepare()
        {
            if (_done) return;
            _done = true;
#if ENABLE_IL2CPP
            // IL2CPP compiles every method ahead of time: skip the reflection and GetFunctionPointer walk at boot.
            return;
#else
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            int compiled = 0;
            foreach (var (type, names) in OpenPath)
                compiled += CompileType(type, names);
            compiled += Compile(typeof(AudioListener).GetProperty(nameof(AudioListener.pause))?.GetSetMethod()) ? 1 : 0;
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            Debug.Log($"ffx pc-menu: {compiled} open-path methods precompiled in {ms:F1} ms");
#endif
        }

        /// <summary>The methods of <paramref name="type"/> named in <paramref name="names"/>, or with null all of them and
        /// all of its nested types' (lambdas and iterators live there); returns how many compiled.</summary>
        internal static int CompileType(Type type, string[] names)
        {
            if (type == null) return 0;
            int compiled = 0;
            foreach (var method in type.GetMethods(Any))
                if ((names == null || Array.IndexOf(names, method.Name) >= 0) && !method.IsAbstract && !method.ContainsGenericParameters
                    && !method.DeclaringType.ContainsGenericParameters)
                    compiled += Compile(method) ? 1 : 0;
            if (names == null)
                foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                    compiled += CompileType(nested, null);
            return compiled;
        }

        private static bool Compile(MethodInfo method)
        {
            if (method == null) return false;
            try { method.MethodHandle.GetFunctionPointer(); return true; }
            catch (Exception) { return false; } // only a head start: a method left uncompiled compiles on its first call
        }
    }
}
