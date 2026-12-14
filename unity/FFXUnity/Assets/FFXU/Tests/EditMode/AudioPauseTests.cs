// FFXU (lane B279, load-audio): sound keeps playing through loading screens and transitions; only owner pauses hold it.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Looks.Foliage;
using FFXU.Runtime.Media;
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
            var audioPauseHolds = typeof(AudioPause)
                .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                .Where(m => m.Name == "Hold")
                .ToHashSet<MethodBase>();
            var setAudioPaused = typeof(FfxGame)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == nameof(FfxGame.SetAudioPaused))
                .ToHashSet<MethodBase>();
            var setListenerPause = typeof(AudioListener).GetProperty(nameof(AudioListener.pause))?.GetSetMethod();
            Assert.That(audioPauseHolds, Is.Not.Empty);
            Assert.That(setAudioPaused, Is.Not.Empty);
            Assert.That(setListenerPause, Is.Not.Null);

            var hits = FindMethodCalls(typeof(AudioPause).Assembly, m =>
                audioPauseHolds.Contains(m) || setAudioPaused.Contains(m) || m == setListenerPause);

            var holdCallers = hits.Where(h => audioPauseHolds.Contains(h.Target)).Select(h => h.RootType).Distinct().ToList();
            Assert.That(holdCallers, Does.Contain(typeof(PauseView)), "the scan sees PauseView (Esc menu)");
            Assert.That(holdCallers, Does.Contain(typeof(BackgroundPower)), "the scan sees BackgroundPower (Pause while minimized)");

            var allowedHolders = new HashSet<Type> { typeof(PauseView), typeof(BackgroundPower) };
            var forbiddenHolders = holdCallers.Where(t => !allowedHolders.Contains(t)).Select(t => t.FullName).OrderBy(n => n).ToList();
            Assert.That(forbiddenHolders, Is.Empty,
                "Only owner-initiated pauses (Esc menu, Pause while minimized) may hold AudioPause; loading/transition holds must not pause sound");

            var audioPauseNativeCallers = hits.Where(h => setAudioPaused.Contains(h.Target)).Select(h => h.RootType).Distinct().ToList();
            var audioPauseListenerCallers = hits.Where(h => h.Target == setListenerPause).Select(h => h.RootType).Distinct().ToList();
            Assert.That(audioPauseNativeCallers, Does.Contain(typeof(AudioPause)), "the scan sees AudioPause -> FfxGame.SetAudioPaused");
            Assert.That(audioPauseListenerCallers, Does.Contain(typeof(AudioPause)), "the scan sees AudioPause -> AudioListener.pause");

            var directAudioCallers = hits
                .Where(h => (setAudioPaused.Contains(h.Target) || h.Target == setListenerPause) && h.RootType != typeof(AudioPause))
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

        [Test]
        public void EscMusicSettingDefaultsToKeepsPlayingRoundTripsAndHonoursCommandLine()
        {
            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                // Fresh settings and old settings.json without PauseMusicInEscMenu both default to Keeps playing (false).
                var fresh = UserSettings.Load(dir);
                Assert.That(fresh.PauseMusicInEscMenu, Is.False, "default: music keeps playing in the Esc menu");

                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"Master\":0.8,\"MusicAtGameSpeed\":false}");
                var old = UserSettings.Load(dir);
                Assert.That(old.PauseMusicInEscMenu, Is.False, "old settings files get the default (Keeps playing)");

                // Round-trip both values.
                old.PauseMusicInEscMenu = true;
                old.Save(dir);
                Assert.That(UserSettings.Load(dir).PauseMusicInEscMenu, Is.True);
                old.PauseMusicInEscMenu = false;
                old.Save(dir);
                Assert.That(UserSettings.Load(dir).PauseMusicInEscMenu, Is.False);

                // Command-line override (--esc-music=play|pause) wins for the run without mutating saved settings.
                Func<string, bool> noFlags = _ => false;
                var savedKeep = UserSettings.Load(dir);
                Assert.That(savedKeep.WithOverrides(k => k == "esc-music" ? "pause" : null, noFlags).PauseMusicInEscMenu, Is.True);
                Assert.That(savedKeep.WithOverrides(k => k == "esc-music" ? "play" : null, noFlags).PauseMusicInEscMenu, Is.False);
                Assert.That(savedKeep.WithOverrides(k => k == "esc-music" ? "bogus" : null, noFlags).PauseMusicInEscMenu, Is.False);
                Assert.That(savedKeep.PauseMusicInEscMenu, Is.False, "override must not mutate saved choice");

                savedKeep.PauseMusicInEscMenu = true;
                Assert.That(savedKeep.WithOverrides(k => k == "esc-music" ? "play" : null, noFlags).PauseMusicInEscMenu, Is.False);
                Assert.That(savedKeep.WithOverrides(k => k == "esc-music" ? "pause" : null, noFlags).PauseMusicInEscMenu, Is.True);
                Assert.That(savedKeep.WithOverrides(k => k == "esc-music" ? "bogus" : null, noFlags).PauseMusicInEscMenu, Is.True);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void EscHoldWithKeepPlayingPausesNonMusicOnlyAndAllowsReplacementMusic()
        {
            _go = new GameObject("AudioPause Esc keep-playing test");
            var host = _go.AddComponent<GameHost>();
            var ui = _go.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            host.View.SetStateForTest(null, new Snapshot { World = new World { Map = 70, PlayerControl = true } }, 1f, 0);
            _view.OpenForTest();
            _view.Resume();

            // Default (Keeps playing): Esc holds voice, effects and movie only — music and ambience stay unpaused.
            UserSettings.Current.PauseMusicInEscMenu = false;
            _view.Open(host, null!, false);
            Assert.That(AudioPause.Held, Is.True);
            Assert.That(AudioPause.Mask, Is.EqualTo(AudioBusMask.NonMusic), "Esc with Keeps playing holds non-music buses only");
            Assert.That(AudioListener.pause, Is.True, "Unity AudioListener pauses one-shot SFX, voice and movie clips");
            Assert.That(AudioReplacementView.ShouldIgnoreListenerPause(AudioKind.Music, loop: true, AudioPause.Mask), Is.True,
                "replacement music keeps playing under Esc");
            Assert.That(AudioReplacementView.ShouldIgnoreListenerPause(AudioKind.Sfx, loop: true, AudioPause.Mask), Is.True,
                "replacement looping ambience keeps playing under Esc");
            Assert.That(AudioReplacementView.ShouldIgnoreListenerPause(AudioKind.Sfx, loop: false, AudioPause.Mask), Is.False,
                "one-shot replacement SFX still pauses under Esc");
            Assert.That(AudioReplacementView.ShouldIgnoreListenerPause(AudioKind.Voice, loop: false, AudioPause.Mask), Is.False,
                "replacement voice still pauses under Esc");
            _view.Resume();
            Assert.That(AudioPause.Mask, Is.EqualTo(AudioBusMask.None));

            // Pauses: Esc holds every bus including music and ambience.
            UserSettings.Current.PauseMusicInEscMenu = true;
            _view.Open(host, null!, false);
            Assert.That(AudioPause.Mask, Is.EqualTo(AudioBusMask.All), "Esc with Pauses holds all buses");
            Assert.That(AudioReplacementView.ShouldIgnoreListenerPause(AudioKind.Music, loop: true, AudioPause.Mask), Is.False,
                "replacement music pauses when Esc music is set to Pauses");
            _view.Resume();
            Assert.That(AudioPause.Mask, Is.EqualTo(AudioBusMask.None));
        }

        [Test]
        public void SharedBusMaskOverlapEscKeepPlayingAndMinimizeRestoresMusicOnly()
        {
            bool listener = false;
            AudioBusMask nativeMask = AudioBusMask.None;
            AudioBusMask notifiedMask = AudioBusMask.None;
            int nativeCalls = 0;
            var holds = new AudioPauseHolds(
                on => listener = on,
                mask => { nativeMask = mask; nativeCalls++; return true; },
                mask => notifiedMask = mask);
            var esc = new PauseHolds.Owner("the Esc menu");
            var min = new PauseHolds.Owner("Pause while minimized");

            // 1. Esc opens with Keeps playing -> holds NonMusic only.
            holds.Hold(esc, AudioBusMask.NonMusic);
            Assert.That(listener, Is.True);
            Assert.That(nativeMask, Is.EqualTo(AudioBusMask.NonMusic));
            Assert.That(notifiedMask, Is.EqualTo(AudioBusMask.NonMusic));
            Assert.That(holds.Mask, Is.EqualTo(AudioBusMask.NonMusic));

            // 2. Minimize joins -> holds All (OR of NonMusic and All = All).
            holds.Hold(min, AudioBusMask.All);
            Assert.That(listener, Is.True);
            Assert.That(nativeMask, Is.EqualTo(AudioBusMask.All));
            Assert.That(notifiedMask, Is.EqualTo(AudioBusMask.All));

            // 3. Minimize releases while Esc stays open -> drops back to NonMusic (music returns, voice/effects/movie stay held).
            holds.Hold(min, AudioBusMask.None);
            Assert.That(listener, Is.True);
            Assert.That(nativeMask, Is.EqualTo(AudioBusMask.NonMusic));
            Assert.That(notifiedMask, Is.EqualTo(AudioBusMask.NonMusic));
            Assert.That(holds.HeldBy(esc), Is.True);
            Assert.That(holds.HeldBy(min), Is.False);

            // 4. Live toggle in Esc from Keeps playing -> Pauses -> Keeps playing updates mask in place.
            holds.Hold(esc, AudioBusMask.All);
            Assert.That(nativeMask, Is.EqualTo(AudioBusMask.All));
            holds.Hold(esc, AudioBusMask.NonMusic);
            Assert.That(nativeMask, Is.EqualTo(AudioBusMask.NonMusic));

            // 5. Esc closes -> None, listener resumes.
            holds.Hold(esc, AudioBusMask.None);
            Assert.That(listener, Is.False);
            Assert.That(nativeMask, Is.EqualTo(AudioBusMask.None));
            Assert.That(notifiedMask, Is.EqualTo(AudioBusMask.None));
            Assert.That(holds.Held, Is.False);
            Assert.That(nativeCalls, Is.EqualTo(6));
        }

        [Test]
        public void OptionsPanelAudioPageHasEscMusicRowAndUpdatesOpenEscHoldLive()
        {
            _go = new GameObject("AudioPause OptionsPanel test");
            var host = _go.AddComponent<GameHost>();
            var ui = _go.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            _view.Options.SuppressSaveForTest = true;
            host.View.SetStateForTest(null, new Snapshot { World = new World { Map = 70, PlayerControl = true } }, 1f, 0);
            _view.OpenForTest();
            _view.Resume();

            // Open directly on Settings; verify default hold is NonMusic and row reads "Keeps playing".
            UserSettings.Current.PauseMusicInEscMenu = false;
            _view.Open(host, null!, settings: true);
            Assert.That(AudioPause.Mask, Is.EqualTo(AudioBusMask.NonMusic));

            Assert.That(_view.Options.TryRowTextForTest(OptionsPanel.AudioPage, "Music in the Esc menu", out string rowText), Is.True,
                "Settings > Audio has 'Music in the Esc menu' row");
            Assert.That(rowText, Does.Contain("Keeps playing"));

            // Toggling the row live while Esc is open immediately updates AudioPause.Mask to All and back.
            _view.Options.StepRowForTest(OptionsPanel.AudioPage, "Music in the Esc menu", 1);
            Assert.That(UserSettings.Current.PauseMusicInEscMenu, Is.True);
            Assert.That(_view.Options.TryRowTextForTest(OptionsPanel.AudioPage, "Music in the Esc menu", out rowText), Is.True);
            Assert.That(rowText, Does.Contain("Pauses"));
            Assert.That(AudioPause.Mask, Is.EqualTo(AudioBusMask.All), "toggling to Pauses takes effect immediately while Esc is open");

            _view.Options.StepRowForTest(OptionsPanel.AudioPage, "Music in the Esc menu", 1);
            Assert.That(UserSettings.Current.PauseMusicInEscMenu, Is.False);
            Assert.That(_view.Options.TryRowTextForTest(OptionsPanel.AudioPage, "Music in the Esc menu", out rowText), Is.True);
            Assert.That(rowText, Does.Contain("Keeps playing"));
            Assert.That(AudioPause.Mask, Is.EqualTo(AudioBusMask.NonMusic), "toggling back to Keeps playing resumes music immediately");

            // Command-line override pins the row with "(this run)" and ignores steps.
            OptionsPanel.EscMusicArgForTest = "pause";
            _view.Options.RefreshForTest(OptionsPanel.AudioPage);
            Assert.That(_view.Options.TryRowTextForTest(OptionsPanel.AudioPage, "Music in the Esc menu", out rowText), Is.True);
            Assert.That(rowText, Does.Contain("Pauses (this run)"));
            _view.Options.StepRowForTest(OptionsPanel.AudioPage, "Music in the Esc menu", 1);
            Assert.That(UserSettings.Current.PauseMusicInEscMenu, Is.False, "CLI override prevents mutating saved pref");

            _view.Resume();
        }

        [Test]
        public void MaskChangeRunsBeforeListenerPauseAndAfterListenerUnpause()
        {
            var events = new List<string>();
            var holds = new AudioPauseHolds(
                on => events.Add($"listener:{on}"),
                (AudioBusMask _) => true,
                mask => events.Add($"mask:{mask}"));
            var esc = new PauseHolds.Owner("the Esc menu");
            var min = new PauseHolds.Owner("Pause while minimized");

            holds.Hold(esc, AudioBusMask.NonMusic);
            Assert.That(events, Is.EqualTo(new[] { "mask:NonMusic", "listener:True" }),
                "ignoreListenerPause must be set on replacement music/ambience BEFORE AudioListener.pause = true");

            events.Clear();
            holds.Hold(min, AudioBusMask.All);
            Assert.That(events, Is.EqualTo(new[] { "mask:All" }));

            events.Clear();
            holds.Hold(min, AudioBusMask.None);
            Assert.That(events, Is.EqualTo(new[] { "mask:NonMusic" }));

            events.Clear();
            holds.Hold(esc, AudioBusMask.None);
            Assert.That(events, Is.EqualTo(new[] { "listener:False", "mask:None" }),
                "AudioListener.pause = false must run BEFORE clearing ignoreListenerPause");
        }

        [Test]
        public void EscMusicCommandLineOverrideMarksRowFixedAndIgnoresUnknownValue()
        {
            const string Row = "Music in the Esc menu";
            try
            {
                OptionsPanel.EscMusicArgForTest = "pause";
                _go = new GameObject("AudioPause CLI override test");
                var ui = _go.AddComponent<Ui>();
                _view = new PauseView(new VisualElement(), ui);
                _view.OpenForTest();
                _view.Options.Show(null, null);
                _view.Options.SetCategory(OptionsPanel.AudioPage);

                var rows = _view.Options.PageRowsForTest(OptionsPanel.AudioPage);
                var entry = rows.First(r => r.Name == Row);
                Assert.That(entry.CommandLine, Is.True, "valid --esc-music override must set row.CommandLine");
                Assert.That(entry.Greyed, Is.True, "valid --esc-music override must carry pc-binding-fixed");
                Assert.That(_view.Options.TryRowTextForTest(OptionsPanel.AudioPage, Row, out string text), Is.True);
                Assert.That(text, Does.Contain("(command line)"));
                Assert.That(text, Does.Contain("Pauses (this run)"));

                _view.Dispose(); _view = null;
                UnityEngine.Object.DestroyImmediate(_go); _go = null;

                OptionsPanel.EscMusicArgForTest = "bogus";
                _go = new GameObject("AudioPause CLI bogus test");
                ui = _go.AddComponent<Ui>();
                _view = new PauseView(new VisualElement(), ui);
                _view.OpenForTest();
                _view.Options.Show(null, null);
                _view.Options.SetCategory(OptionsPanel.AudioPage);

                rows = _view.Options.PageRowsForTest(OptionsPanel.AudioPage);
                entry = rows.First(r => r.Name == Row);
                Assert.That(entry.CommandLine, Is.False, "unknown --esc-music value must not lock the row");
                Assert.That(entry.Greyed, Is.False, "unknown --esc-music value must not grey the row");
                Assert.That(_view.Options.TryRowTextForTest(OptionsPanel.AudioPage, Row, out text), Is.True);
                Assert.That(text, Does.Not.Contain("(command line)"));
            }
            finally
            {
                OptionsPanel.EscMusicArgForTest = null;
            }
        }
    }
}
