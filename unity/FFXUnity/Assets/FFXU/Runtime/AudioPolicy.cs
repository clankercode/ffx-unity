#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Whether this run makes sound, decided once from the command line. A headless run (batch mode, the null graphics
    /// device, or a self-test, benchmark or shot) is muted unless <c>--audio</c> (or <c>--unmute</c>) asks for sound;
    /// <c>--mute</c> mutes any run. A run muted by default (headless) still runs the game's mix (the native core mixes and
    /// GameAudio pulls, so the game's sound timing and its voice-bank reads stay those of a normal run); only what reaches
    /// the device is silence: Unity's listener volume is 0, and the game mix, sound replacements, a movie's own
    /// soundtrack and the self-test tone all follow <see cref="Muted"/>. Under <c>--mute</c> GameAudio isn't attached at
    /// all (GameHost): nothing pulls the mix, and the core's feeder follows the wall clock (the sweep's and benches' timing).
    /// Unity's engine audio starts before any managed code, so a headless run still needs
    /// <c>tools/headless-env.sh</c> to keep it off the desktop's sound devices (docs/building.md).
    /// </summary>
    public static class AudioPolicy
    {
        private static (bool muted, string reason)? _decided;

        /// <summary>True when nothing this run plays may be heard.</summary>
        public static bool Muted => Decided.muted;

        /// <summary>Why: <c>headless</c>, <c>--mute</c>, <c>--audio</c> or <c>default</c>.</summary>
        public static string Reason => Decided.reason;

        private static (bool muted, string reason) Decided =>
            _decided ??= Decide(Environment.GetCommandLineArgs(), Application.isBatchMode,
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => _decided = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Apply()
        {
            // Only a muted run writes the listener volume here: OptionsPanel.ApplyAudio sets Master × Background at
            // BeforeSceneLoad too, in no fixed order with this, and a 1 written after it would undo Master until the game
            // starts (ApplyAudio keeps a muted run's listener at 0 itself).
            if (Muted) AudioListener.volume = 0;
            Debug.Log($"FFXU audio: {(Muted ? "muted" : "on")} ({Reason})");
        }

        /// <summary>The rule: <c>--mute</c> mutes; else <c>--audio</c>/<c>--unmute</c> plays; else a headless run
        /// (<paramref name="batchMode"/>, <paramref name="nullDevice"/>, or a self-ending flag) is muted.</summary>
        public static (bool muted, string reason) Decide(string[] args, bool batchMode, bool nullDevice)
        {
            bool mute = false, audio = false;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--mute") mute = true;
                else if (args[i] == "--audio" || args[i] == "--unmute") audio = true;
            }
            if (mute) return (true, "--mute");
            if (audio) return (false, "--audio");
            if (batchMode || nullDevice || Boot.IsSelfEnding(args)) return (true, "headless");
            return (false, "default");
        }
    }
}
