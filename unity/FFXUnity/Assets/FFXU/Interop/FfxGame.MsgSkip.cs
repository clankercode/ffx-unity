// FFXU (lane B98, msg-skip): fast dismiss of unvoiced field dialogue lines (native/include/ffx_unity_msg_skip.h).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_message_skip(IntPtr g, int fast);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_cutscene_skip_active(IntPtr g, int active);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_message_voice_x1_ms(IntPtr g, uint window, int closed);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_cutscene_skip_presses(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_cutscene_skip_choice_seen(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_cutscene_skip_ui_hold(IntPtr g, int hold);

        private bool _noCutsceneSkipPacer;
        private bool _noCutsceneSkipUiHold;
        private bool _noMessageSkip;
        private bool _noCutsceneSkipActive;
        private bool _noMessageVoiceX1Ms;

        /// <summary>
        /// Sets fast message skip on (<c>true</c>, default: 1/10 of the game's lock in game ticks with a 0.15 s
        /// real-time floor) or off (<c>false</c>, Classic: the game's own lock).
        /// </summary>
        public void SetMessageSkip(bool fast)
        {
            if (_noMessageSkip) return;
            try { ffxu_set_message_skip(_game, fast ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noMessageSkip = true; }
        }

        /// <summary>
        /// Review B294: tells the native voice hold whether FFXU's cutscene skip runs; while it does, a voiced line's
        /// end is never held above ×1, so the skip stays as fast as before.
        /// </summary>
        public void SetCutsceneSkipActive(bool active)
        {
            if (_noCutsceneSkipActive) return;
            try { ffxu_set_cutscene_skip_active(_game, active ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noCutsceneSkipActive = true; }
        }

        /// <summary>
        /// Lane B344: the native pacer's Confirm presses since the running (or last) cutscene skip started, or <c>-1</c>
        /// when the plug-in has no pacer (an older plug-in: the skip then taps from C# as before).
        /// </summary>
        public long CutsceneSkipPresses()
        {
            if (_noCutsceneSkipPacer) return -1;
            try { return ffxu_cutscene_skip_presses(_game); }
            catch (EntryPointNotFoundException) { _noCutsceneSkipPacer = true; return -1; }
        }

        /// <summary>
        /// Lane B344: whether the native pacer saw a choice or a number entry open on the last update the skip ran (it
        /// never presses Confirm then); the skip stops with <c>StopReason.Choice</c> and hands it back.
        /// </summary>
        public bool CutsceneSkipChoiceSeen()
        {
            if (_noCutsceneSkipPacer) return false;
            try { return ffxu_cutscene_skip_choice_seen(_game) != 0; }
            catch (EntryPointNotFoundException) { _noCutsceneSkipPacer = true; return false; }
        }

        /// <summary>
        /// Lane B344 review: tells the native pacer that the skip sees a movie or an FFXU screen owning input, so it
        /// presses nothing from the game's next update instead of a Unity frame later. Old plug-ins: no-op.
        /// </summary>
        public void SetCutsceneSkipUiHold(bool hold)
        {
            if (_noCutsceneSkipUiHold) return;
            try { ffxu_set_cutscene_skip_ui_hold(_game, hold ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noCutsceneSkipUiHold = true; }
        }

        /// <summary>
        /// Lane B307 + B311: the voiced line's ×1 duration in ms (capped at 4000) for <paramref name="window"/> (0..7),
        /// <c>-1</c> if unvoiced or inactive, <c>0</c> if voiced and still playing. With <paramref name="closed"/>
        /// false, reads only the active slot; with <paramref name="closed"/> true, reads the outgoing closed/turned
        /// slot (cleared on room change and save load).
        /// </summary>
        public int MessageVoiceX1Ms(uint window, bool closed = false)
        {
            if (_noMessageVoiceX1Ms) return -1;
            try { return ffxu_message_voice_x1_ms(_game, window, closed ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noMessageVoiceX1Ms = true; return -1; }
        }
    }
}
