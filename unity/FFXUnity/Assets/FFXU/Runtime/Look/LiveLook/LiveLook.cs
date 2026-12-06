// FFXU (lane B67, live-look): the one Classic / Remastered look state, switchable while playing (F7, Settings › Graphics).
#nullable enable
using System;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;
using FFXU.Runtime.Allocation;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// The whole game's look: Classic (the game's own picture, what the developer-save sweep measures) or Remastered
    /// (FFXU's features). Every remaster feature reads <see cref="Classic"/> each frame, or reacts to
    /// <see cref="Changed"/>, so a switch shows on the next frame with no reload.
    /// <list type="bullet">
    /// <item><c>--look=classic</c> or <c>--look=remastered</c> pins the look for the run (<see cref="Pinned"/>): F7 and
    /// the Settings row do nothing. Pinned Classic (<see cref="ClassicOnly"/>, the sweep) builds nothing of the
    /// Remastered look at all, as before this lane.</item>
    /// <item>Otherwise the saved setting (<see cref="UserSettings.ClassicLook"/>) chooses the start, and both looks stay
    /// resident: the Remastered parts are built in Classic too and only switched off, so a press costs no build.</item>
    /// </list>
    /// </summary>
    public static class LiveLook
    {
        private static bool _ready, _classic, _pinned;
        private static int _revision, _changedFrame = -1;

        /// <summary>The look drawn now: true for Classic.</summary>
        public static bool Classic { get { Ensure(); return _classic; } }
        /// <summary>The command line chose the look (<c>--look=</c>): it can't change in this run.</summary>
        public static bool Pinned { get { Ensure(); return _pinned; } }
        /// <summary>Classic for the whole run (<c>--look=classic</c>): Remastered parts need not be built at all.</summary>
        public static bool ClassicOnly => Pinned && Classic;
        /// <summary>The look can change in this run (F7, the Settings row): Remastered parts must stay resident.</summary>
        public static bool Switchable => !Pinned;
        /// <summary>Goes up on every change (a feature that polls compares it with the one it last saw).</summary>
        public static int Revision => _revision;
        /// <summary><see cref="Time.frameCount"/> of the last change, or -1.</summary>
        public static int ChangedFrame => _changedFrame;

        /// <summary>Raised on a change, with the new look (true: Classic), before the frame's views update.</summary>
        public static event Action<bool>? Changed;

        /// <summary><c>--look=</c>'s value: true for Classic, false for Remastered, null when absent or unknown.</summary>
        public static bool? Parse(string? arg) => arg?.ToLowerInvariant() switch
        {
            "classic" or "original" or "vanilla" => true,
            "remastered" or "remaster" or "new" => false,
            _ => null,
        };

        private static void Ensure()
        {
            if (_ready) return;
            _ready = true;
            var forced = Parse(GameSettings.Arg("look"));
            _pinned = forced.HasValue;
            _classic = forced ?? Saved();
        }

        private static bool Saved()
        {
            try { return UserSettings.Current.ClassicLook; }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return false; }
        }

        /// <summary>
        /// Sets the look. False when pinned by the command line (nothing changes); true otherwise, also when it
        /// already was <paramref name="classic"/>. <paramref name="source"/> names the caller for the log.
        /// </summary>
        private static readonly int SetSlot = LiveLookProfile.Register("FFXU.LiveLook.Set");

        public static bool Set(bool classic, string source)
        {
            using (LiveLookProfile.Enter(SetSlot))
            {
                Ensure();
                if (_pinned)
                {
                    Debug.Log($"ffxu look: {source} ignored: --look={(_classic ? "classic" : "remastered")} pins the look for this run");
                    return false;
                }
                if (classic == _classic) return true;
                _classic = classic;
                _revision++;
                _changedFrame = Time.frameCount;
                Debug.Log($"ffxu look: {(classic ? "Classic" : "Remastered")} ({source}, frame {_changedFrame})");
                Changed?.Invoke(classic);
                return true;
            }
        }

        /// <summary>Switches to the other look (F7). False when pinned.</summary>
        public static bool Toggle(string source) => Set(!Classic, source);

        /// <summary>The Settings row's value.</summary>
        public static string Label => Classic ? "Classic" : "Remastered";

        /// <summary>Tests: a fresh state as if the run had (or hadn't) pinned it. Clears the listeners.</summary>
        internal static void ResetForTest(bool classic, bool pinned)
        {
            _ready = true; _classic = classic; _pinned = pinned; _revision = 0; _changedFrame = -1; Changed = null;
        }
        /// <summary>Tests: forget the state (the next read takes the command line and the saved setting again).</summary>
        internal static void ForgetForTest() { _ready = false; _revision = 0; _changedFrame = -1; Changed = null; }
    }

    /// <summary>
    /// Lane B75: per-subscriber timing for <see cref="LiveLook"/> and look features. Always emits a
    /// <see cref="ProfilerMarker"/> (for Development/Profiler builds and B71 frame-audit); when
    /// <see cref="Enabled"/> is set (<c>--live-look-markers</c>), also records per-frame Stopwatch ticks and
    /// managed allocations in a 4-frame ring so non-Development player builds report exact subscriber costs.
    /// </summary>
    public static class LiveLookProfile
    {
        public static bool Enabled;
        private const int MaxSlots = 32;
        private const int Ring = 4;

        private struct Slot
        {
            public string Name;
            public ProfilerMarker Marker;
            public int[] Frames;
            public long[] Ticks;
            public long[] Bytes;
            public int[] Calls;
        }

        private static readonly Slot[] Slots = new Slot[MaxSlots];
        private static int _count;

        public static int SlotCount => _count;
        public static string SlotName(int id) => id >= 0 && id < _count ? Slots[id].Name : "";

        public static int Register(string name)
        {
            for (int i = 0; i < _count; i++)
                if (string.Equals(Slots[i].Name, name, StringComparison.Ordinal)) return i;
            if (_count >= MaxSlots) return -1;
            int id = _count++;
            Slots[id] = new Slot
            {
                Name = name,
                Marker = new ProfilerMarker(name),
                Frames = new int[Ring],
                Ticks = new long[Ring],
                Bytes = new long[Ring],
                Calls = new int[Ring],
            };
            for (int i = 0; i < Ring; i++) Slots[id].Frames[i] = -1;
            return id;
        }

        public static Scope Enter(int id)
        {
            if (id < 0 || id >= _count) return default;
            var auto = Slots[id].Marker.Auto();
            if (!Enabled) return new Scope(auto, -1, 0, 0);
            return new Scope(auto, id, Stopwatch.GetTimestamp(), AllocCounter.TotalBytes());
        }

        public static void ReadFrame(int id, int frame, out double ms, out long bytes, out int calls)
        {
            ms = 0; bytes = 0; calls = 0;
            if (id < 0 || id >= _count) return;
            int idx = frame & (Ring - 1);
            if (Slots[id].Frames[idx] != frame) return;
            ms = Slots[id].Ticks[idx] * 1000.0 / Stopwatch.Frequency;
            bytes = Slots[id].Bytes[idx];
            calls = Slots[id].Calls[idx];
        }

        public readonly struct Scope : IDisposable
        {
            private readonly ProfilerMarker.AutoScope _auto;
            private readonly int _id;
            private readonly long _startTicks;
            private readonly long _startBytes;

            internal Scope(ProfilerMarker.AutoScope auto, int id, long startTicks, long startBytes)
            {
                _auto = auto; _id = id; _startTicks = startTicks; _startBytes = startBytes;
            }

            public void Dispose()
            {
                if (_id >= 0)
                {
                    long dt = Stopwatch.GetTimestamp() - _startTicks;
                    long db = AllocCounter.Since(_startBytes);
                    int frame = Time.frameCount;
                    int idx = frame & (Ring - 1);
                    ref var s = ref Slots[_id];
                    if (s.Frames[idx] != frame)
                    {
                        s.Frames[idx] = frame;
                        s.Ticks[idx] = dt;
                        s.Bytes[idx] = db >= 0 ? db : -1;
                        s.Calls[idx] = 1;
                    }
                    else
                    {
                        s.Ticks[idx] += dt;
                        if (db > 0) s.Bytes[idx] += db;
                        else if (db < 0) s.Bytes[idx] = -1;
                        s.Calls[idx]++;
                    }
                }
                _auto.Dispose();
            }
        }
    }

    /// <summary>F7: the look's key, read before every view's update so the frame of the press is the other look.</summary>
    [DefaultExecutionOrder(-200)]
    internal sealed class LiveLookDriver : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode || FindAnyObjectByType<LiveLookDriver>() != null) return;
            var go = new GameObject("FFXU live look") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<LiveLookDriver>();
            if (LiveLook.Switchable) go.AddComponent<LiveLookWarmup>();
            if (LiveLookSelfTest.Wanted) go.AddComponent<LiveLookSelfTest>();
            Debug.Log($"ffxu look: {LiveLook.Label}{(LiveLook.Pinned ? " (command line: pinned)" : " (F7 switches)")}");
        }

        private void Update()
        {
            if (FfxuKeys.PressedFree(GameHost.Instance, FfxuAction.LookToggle, allowPcMenu: true)) ToggleFromKey();
        }

        /// <summary>Lane B86: F7 switches the look (or keeps a pinned one) and shows the status toast.</summary>
        internal static void ToggleFromKey()
        {
            LiveLook.Toggle("F7");
            UI.Ui.Instance?.ShowLookToast(LiveLook.Classic, LiveLook.Pinned);
        }
    }
}
