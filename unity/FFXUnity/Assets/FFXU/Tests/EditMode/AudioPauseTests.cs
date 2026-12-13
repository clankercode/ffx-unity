// FFXU (lane B279, load-audio): sound keeps playing through loading screens and transitions; only owner pauses hold it.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Looks.Foliage;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class AudioPauseTests
    {
        private GameObject? _go;
        private PauseView? _view;

        [TearDown]
        public void TearDown()
        {
            if (_view != null) { _view.Dispose(); _view = null; }
            if (_go != null) { UnityEngine.Object.DestroyImmediate(_go); _go = null; }
            AudioListener.pause = false;
        }

        private static Type RootDeclaringType(Type t)
        {
            while (t.DeclaringType != null) t = t.DeclaringType;
            return t;
        }

        private static List<(Type RootType, MethodBase Caller, MethodBase Target)> FindMethodCalls(
            Assembly assembly,
            Func<MethodBase, bool> predicate)
        {
            var codes = new Dictionary<short, OpCode>();
            foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.GetValue(null) is OpCode op) codes[op.Value] = op;

            var hits = new List<(Type, MethodBase, MethodBase)>();
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var type in assembly.GetTypes())
            {
                var root = RootDeclaringType(type);
                var typeArgs = type.IsGenericType ? type.GetGenericArguments() : null;
                foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
                {
                    var il = method.GetMethodBody()?.GetILAsByteArray();
                    if (il == null) continue;
                    var methodArgs = method is MethodInfo mi && mi.IsGenericMethod ? mi.GetGenericArguments() : null;
                    for (int i = 0; i < il.Length;)
                    {
                        short value = il[i] == 0xfe ? (short)(0xfe00 | il[i + 1]) : il[i];
                        i += il[i] == 0xfe ? 2 : 1;
                        var op = codes[value];
                        if (op.OperandType == OperandType.InlineMethod)
                        {
                            int token = BitConverter.ToInt32(il, i);
                            try
                            {
                                var target = method.Module.ResolveMethod(token, typeArgs, methodArgs);
                                if (target != null && predicate(target))
                                    hits.Add((root, method, target));
                            }
                            catch (ArgumentException) { }
                        }
                        i += op.OperandType switch
                        {
                            OperandType.InlineNone => 0,
                            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                            OperandType.InlineVar => 2,
                            OperandType.InlineI8 or OperandType.InlineR => 8,
                            OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                            _ => 4,
                        };
                    }
                }
            }
            return hits;
        }

        [Test]
        public void OnlyOwnerInitiatedPausesHoldProcessAudio()
        {
            var audioPauseHold = typeof(AudioPause).GetMethod("Hold", BindingFlags.NonPublic | BindingFlags.Static);
            var setAudioPaused = typeof(FfxGame).GetMethod(nameof(FfxGame.SetAudioPaused), BindingFlags.Public | BindingFlags.Static);
            var setListenerPause = typeof(AudioListener).GetProperty(nameof(AudioListener.pause))?.GetSetMethod();
            Assert.That(audioPauseHold, Is.Not.Null);
            Assert.That(setAudioPaused, Is.Not.Null);
            Assert.That(setListenerPause, Is.Not.Null);

            var hits = FindMethodCalls(typeof(AudioPause).Assembly, m =>
                m == audioPauseHold || m == setAudioPaused || m == setListenerPause);

            var holdCallers = hits.Where(h => h.Target == audioPauseHold).Select(h => h.RootType).Distinct().ToList();
            Assert.That(holdCallers, Does.Contain(typeof(PauseView)), "the scan sees PauseView (Esc menu)");
            Assert.That(holdCallers, Does.Contain(typeof(BackgroundPower)), "the scan sees BackgroundPower (Pause while minimized)");

            var allowedHolders = new HashSet<Type> { typeof(PauseView), typeof(BackgroundPower) };
            var forbiddenHolders = holdCallers.Where(t => !allowedHolders.Contains(t)).Select(t => t.FullName).OrderBy(n => n).ToList();
            Assert.That(forbiddenHolders, Is.Empty,
                "Only owner-initiated pauses (Esc menu, Pause while minimized) may hold AudioPause; loading/transition holds must not pause sound");

            var audioPauseNativeCallers = hits.Where(h => h.Target == setAudioPaused).Select(h => h.RootType).Distinct().ToList();
            var audioPauseListenerCallers = hits.Where(h => h.Target == setListenerPause).Select(h => h.RootType).Distinct().ToList();
            Assert.That(audioPauseNativeCallers, Does.Contain(typeof(AudioPause)), "the scan sees AudioPause -> FfxGame.SetAudioPaused");
            Assert.That(audioPauseListenerCallers, Does.Contain(typeof(AudioPause)), "the scan sees AudioPause -> AudioListener.pause");

            var directAudioCallers = hits
                .Where(h => (h.Target == setAudioPaused || h.Target == setListenerPause) && h.RootType != typeof(AudioPause))
                .Select(h => $"{h.RootType.FullName}.{h.Caller.Name} -> {h.Target.DeclaringType?.Name}.{h.Target.Name}")
                .Distinct()
                .OrderBy(s => s)
                .ToList();
            Assert.That(directAudioCallers, Is.Empty,
                "Only AudioPause may toggle AudioListener.pause or FfxGame.SetAudioPaused");
        }

        [Test]
        public void EscMenuPauseViewHoldsAndReleasesProcessAudio()
        {
            _go = new GameObject("AudioPause Esc test");
            var host = _go.AddComponent<GameHost>();
            var ui = _go.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            host.View.SetStateForTest(null, new Snapshot { World = new World { Map = 70, PlayerControl = true } }, 1f, 0);
            _view.OpenForTest();
            _view.Resume();

            Assert.That(AudioPause.Held, Is.False, "closed menu does not hold sound");
            Assert.That(AudioListener.pause, Is.False);

            _view.Open(host, null!, false);
            Assert.That(AudioPause.Held, Is.True, "Esc menu holds sound while open");
            Assert.That(AudioListener.pause, Is.True, "Esc menu pauses Unity AudioListener");

            _view.Resume();
            Assert.That(AudioPause.Held, Is.False, "closing Esc menu releases sound");
            Assert.That(AudioListener.pause, Is.False, "closing Esc menu resumes Unity AudioListener");
        }

        [Test]
        public void LongRoomLoadAndFoliageRevealHoldsKeepSoundPlayingWhileParkingUpdates()
        {
            var updatePause = new PauseHolds();
            bool gameUpdatesPaused = false;
            bool listenerPaused = false;
            bool nativeAudioPaused = false;
            var audio = new AudioPauseHolds(
                on => listenerPaused = on,
                on => { nativeAudioPaused = on; return true; });

            var roomPauseOwner = new PauseHolds.Owner("room load");
            var foliagePauseOwner = new PauseHolds.Owner("foliage reveal");
            var escOwner = new PauseHolds.Owner("the Esc menu");
            var minOwner = new PauseHolds.Owner("Pause while minimized");

            void HoldUpdates(object owner, bool on)
            {
                updatePause.Set(owner, on, out bool flip);
                if (flip) gameUpdatesPaused = on;
            }

            // 1. A 10-second cold room-load hold (far beyond the old 0.25 s delay) parks updates so no cutscene or
            //    voice starts unseen, while leaving both Unity and native audio unpaused throughout.
            var roomHold = new RoomLoadHold();
            Assert.That(roomHold.Step("/map/ptkl/ptkl01/", "/map/ptkl/ptkl00/", isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 100, now: 10.0),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            HoldUpdates(roomPauseOwner, true);
            Assert.That(gameUpdatesPaused, Is.True);
            Assert.That(audio.Held || listenerPaused || nativeAudioPaused || audio.NativePauses != 0, Is.False);

            Assert.That(roomHold.Step("/map/ptkl/ptkl01/", "/map/ptkl/ptkl00/", isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 100, now: 20.0),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(gameUpdatesPaused, Is.True);
            Assert.That(audio.NativePauses, Is.EqualTo(0), "a 10 s room load must not pause the sound");

            // 2. Hand off to a 1.5-second foliage reveal hold under black cover: updates stay parked, sound plays on.
            Assert.That(roomHold.Step("/map/ptkl/ptkl01/", "/map/ptkl/ptkl01/", isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: false, suppressed: false, update: 100, now: 20.1),
                Is.EqualTo(RoomLoadHold.Decision.Release));
            HoldUpdates(roomPauseOwner, false);

            var foliageHold = new FoliageRevealHold();
            Assert.That(foliageHold.Step("/map/ptkl/ptkl01/", settingUp: true, covered: true, allowed: true, now: 20.1),
                Is.EqualTo(FoliageRevealHold.Decision.Hold));
            HoldUpdates(foliagePauseOwner, true);
            Assert.That(foliageHold.Step("/map/ptkl/ptkl01/", settingUp: true, covered: true, allowed: true, now: 21.6),
                Is.EqualTo(FoliageRevealHold.Decision.None));
            Assert.That(gameUpdatesPaused, Is.True);
            Assert.That(audio.Held || listenerPaused || nativeAudioPaused || audio.NativePauses != 0, Is.False,
                "a 1.5 s foliage reveal hold must not pause the sound");

            // 3. Player minimizes or opens Esc during the hold: sound pauses immediately and stays paused when the
            //    foliage hold ends.
            audio.Hold(minOwner, true);
            HoldUpdates(minOwner, true);
            audio.Hold(escOwner, true);
            HoldUpdates(escOwner, true);
            Assert.That(listenerPaused && nativeAudioPaused, Is.True);
            Assert.That(audio.NativePauses, Is.EqualTo(1));

            Assert.That(foliageHold.Step("/map/ptkl/ptkl01/", settingUp: false, covered: true, allowed: true, now: 21.7),
                Is.EqualTo(FoliageRevealHold.Decision.Release));
            HoldUpdates(foliagePauseOwner, false);
            Assert.That(gameUpdatesPaused && listenerPaused && nativeAudioPaused, Is.True);

            audio.Hold(minOwner, false);
            HoldUpdates(minOwner, false);
            Assert.That(gameUpdatesPaused && listenerPaused && nativeAudioPaused, Is.True, "Esc still holds both");

            audio.Hold(escOwner, false);
            HoldUpdates(escOwner, false);
            Assert.That(gameUpdatesPaused || listenerPaused || nativeAudioPaused || audio.Held, Is.False);
        }

        [Test]
        public void AudioPauseHoldsLogsHolderNameAndDuration()
        {
            double now = 100.0;
            bool bridgeReady = false, listener = false, native = false;
            var logs = new List<string>();
            var holds = new AudioPauseHolds(
                on => listener = on,
                on => { if (on && !bridgeReady) return false; native = on; return true; },
                msg => logs.Add(msg),
                () => now);
            var min = new PauseHolds.Owner("Pause while minimized");

            holds.Hold(min, true);
            Assert.That(listener, Is.True);
            Assert.That(native, Is.False);
            Assert.That(logs.Count, Is.EqualTo(1));
            Assert.That(logs[0], Does.Contain("+holder=\"Pause while minimized\"").And.Contain("native=0"));

            now = 100.125;
            bridgeReady = true;
            holds.SyncNative();
            Assert.That(native, Is.True);
            Assert.That(holds.NativePauses, Is.EqualTo(1));
            Assert.That(logs.Count, Is.EqualTo(2));
            Assert.That(logs[1], Does.Contain("native-sync").And.Contain("nativePauses=1"));

            now = 100.450;
            holds.Hold(min, false);
            Assert.That(listener || native, Is.False);
            Assert.That(logs.Count, Is.EqualTo(3));
            Assert.That(logs[2], Does.Contain("-holder=\"Pause while minimized\"").And.Contain("held=450ms").And.Contain("active=0"));
        }

        [Test]
        public void MinimizePausePolicyOnlyPausesWhenHiddenAndEnabledAndSharesWithEsc()
        {
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Focused, pauseWhenMinimized: true), Is.False);
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Unfocused, pauseWhenMinimized: true), Is.False);
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Hidden, pauseWhenMinimized: false), Is.False);
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Hidden, pauseWhenMinimized: true), Is.True);

            bool listener = false, native = false;
            var holds = new AudioPauseHolds(on => listener = on, on => { native = on; return true; });
            var esc = new PauseHolds.Owner("the Esc menu");
            var min = new PauseHolds.Owner("Pause while minimized");

            holds.Hold(min, BackgroundPolicy.GamePaused(WindowState.Hidden, pauseWhenMinimized: true));
            Assert.That(listener && native && holds.Held, Is.True);
            Assert.That(holds.NativePauses, Is.EqualTo(1));

            holds.Hold(esc, true);
            holds.Hold(min, BackgroundPolicy.GamePaused(WindowState.Focused, pauseWhenMinimized: true));
            Assert.That(listener && native && holds.HeldBy(esc), Is.True, "restoring from minimize keeps Esc pause");

            holds.Hold(esc, false);
            Assert.That(listener || native || holds.Held, Is.False);
        }
    }
}
