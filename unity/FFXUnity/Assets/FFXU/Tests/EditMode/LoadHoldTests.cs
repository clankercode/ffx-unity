// FFXU (lane B95, load-hold): EditMode tests for the room-load hold rule, PngDecoder, and MapPrefetch helpers.
#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace FFXU.Tests
{
    public sealed class LoadHoldTests
    {
        private const string Ptkl00 = "/map/ptkl/ptkl00/";
        private const string Ptkl01 = "/map/ptkl/ptkl01/";
        private const string Bsil00 = "/map/bsil/bsil00/";

        [Test]
        public void HoldsWhileIncomingRoomAssetsLoadAndReleasesOnFirstShownFrame()
        {
            var hold = new RoomLoadHold();

            // First snapshot after TkInitScene: eye=(0,0,0), no actors placed yet -> wait one tick for setup.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, update: 489, now: 10.00),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);

            // Next tick: room initialized (camera/actors placed) while map still imports -> hold engages.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 490, now: 10.03),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            Assert.That(hold.Holding, Is.True);
            Assert.That(hold.HeldLevel, Is.EqualTo(Ptkl01));

            // Subsequent frames while map and characters finish loading -> stay held (no repeat Hold).
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 490, now: 12.50),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.True);

            // First shown frame (shownLevel == targetLevel) -> release.
            Assert.That(hold.Step(Ptkl01, Ptkl01, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: false, suppressed: false, update: 490, now: 13.03),
                Is.EqualTo(RoomLoadHold.Decision.Release));
            Assert.That(hold.Holding, Is.False);
            Assert.That(hold.HeldLevel, Is.EqualTo(""));
            Assert.That(hold.LastHoldMs, Is.EqualTo(3000.0).Within(1.0));
        }

        [Test]
        public void RoomReadyWithinFirstFrameIsNeverHeld()
        {
            var hold = new RoomLoadHold();

            // UpdateMap revealed the parked/cached room on the first frame -> shownLevel already matches.
            Assert.That(hold.Step(Bsil00, Bsil00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: false, suppressed: false, update: 50, now: 5.0),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);
            Assert.That(hold.LastHoldMs, Is.EqualTo(0.0));
        }

        [Test]
        public void DoesNotHoldWhileGameIsStillLoadingOrSettlingWithoutMissingAssets()
        {
            var hold = new RoomLoadHold();

            // Game still has MapChange / SceneLoading / CharactersLoading active -> do not freeze it.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: true,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 10, now: 1.0),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);

            // Map and placed actors are already ready; MayReveal is only waiting on settling -> do not freeze it.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: false, suppressed: false, update: 11, now: 1.1),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);
        }

        [Test]
        public void SlowSingleSetupTickDoesNotPrematurelyHoldBeforeUpdateAdvances()
        {
            var hold = new RoomLoadHold();

            // Enter at update 217 with eye=(0,0,0), 0 actors (like klyt00 whose setup tick takes ~283 ms).
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, update: 217, now: 20.00),
                Is.EqualTo(RoomLoadHold.Decision.None));
            // Still same update 217 after 300 ms -> must NOT park on eye=(0,0,0).
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, update: 217, now: 20.30),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);

            // Once an update passes (2D-only room with no camera/actors) and InitWaitAfterTickSeconds elapsed -> holds.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, update: 218, now: 20.32),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            Assert.That(hold.Holding, Is.True);
        }

        [Test]
        public void FallbackHoldsAfterSameTickSafetyLimitIfRoomNeverAdvances()
        {
            var hold = new RoomLoadHold();

            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, update: 100, now: 30.00),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, update: 100, now: 30.51),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            Assert.That(hold.Holding, Is.True);
        }

        [Test]
        public void LimitReleasesBrokenRoomAndDoesNotReholdUntilNextRoom()
        {
            var hold = new RoomLoadHold(limitSeconds: 5.0);

            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 500, now: 100.0),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 500, now: 104.9),
                Is.EqualTo(RoomLoadHold.Decision.None));

            // At the limit, release with TimedOutRelease so a broken room never hangs.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 500, now: 105.0),
                Is.EqualTo(RoomLoadHold.Decision.TimedOutRelease));
            Assert.That(hold.Holding, Is.False);
            Assert.That(hold.HasTimedOut, Is.True);
            Assert.That(hold.TimedOutFor(Ptkl01), Is.True);
            Assert.That(hold.LastHoldMs, Is.EqualTo(5000.0).Within(1.0));

            // Same broken room must not re-hold.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 510, now: 106.0),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);

            // Moving to a different room clears the timeout and allows normal holding again.
            Assert.That(hold.Step(Bsil00, Ptkl01, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 520, now: 107.0),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            Assert.That(hold.Holding, Is.True);
            Assert.That(hold.HasTimedOut, Is.False);
        }

        [Test]
        public void TimedOutRoomRevealedLaterClearsTheTimeoutAndCostsNothing()
        {
            var hold = new RoomLoadHold(limitSeconds: 5.0);
            hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 500, now: 100.0);
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 500, now: 105.0),
                Is.EqualTo(RoomLoadHold.Decision.TimedOutRelease));

            // Review fix: the room is shown later, when its import ends (the timeout no longer shows it empty).
            Assert.That(hold.Step(Ptkl01, Ptkl01, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: false, suppressed: false, update: 560, now: 107.0),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.HasTimedOut, Is.False, "StateView3D ticks the hold every frame while HasTimedOut");
            Assert.That(hold.Holding, Is.False);
        }

        [Test]
        public void SuppressionReleasesActiveHoldAndBlocksNewHolds()
        {
            var hold = new RoomLoadHold();

            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, update: 10, now: 1.0),
                Is.EqualTo(RoomLoadHold.Decision.Hold));

            // e.g. full-screen movie starts or setup overlay appears -> release immediately.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: true, update: 10, now: 1.5),
                Is.EqualTo(RoomLoadHold.Decision.Release));
            Assert.That(hold.Holding, Is.False);

            // Stay unheld while suppressed.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: true, update: 12, now: 2.0),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);
        }

        [Test]
        public void SharedPauseAndAudioHoldsCoexistWithOtherOwners()
        {
            var pause = new PauseHolds();
            bool nativePaused = false;
            bool listenerPaused = false;
            bool nativeAudioPaused = false;
            var audio = new AudioPauseHolds(
                on => listenerPaused = on,
                on => { nativeAudioPaused = on; return true; });

            var roomPauseOwner = new PauseHolds.Owner("room load");
            var escPauseOwner = new PauseHolds.Owner("the Pause row");
            var roomAudioOwner = new PauseHolds.Owner("room load");
            var escAudioOwner = new PauseHolds.Owner("the Pause row");
            var hold = new RoomLoadHold();

            void Apply(RoomLoadHold.Decision d)
            {
                if (d == RoomLoadHold.Decision.Hold)
                {
                    pause.Set(roomPauseOwner, true, out bool flip);
                    if (flip) nativePaused = true;
                    audio.Hold(roomAudioOwner, true);
                }
                else if (d == RoomLoadHold.Decision.Release || d == RoomLoadHold.Decision.TimedOutRelease)
                {
                    audio.Hold(roomAudioOwner, false);
                    pause.Set(roomPauseOwner, false, out bool flip);
                    if (flip) nativePaused = false;
                }
            }

            // Room load engages both holds.
            Apply(hold.Step(Ptkl01, Ptkl00, true, false, true, true, false, 490, 10.0));
            Assert.That(nativePaused, Is.True);
            Assert.That(listenerPaused, Is.True);
            Assert.That(nativeAudioPaused, Is.True);

            // Esc / minimized hold arrives during room load.
            pause.Set(escPauseOwner, true, out bool escFlip);
            Assert.That(escFlip, Is.False, "already paused by room load");
            audio.Hold(escAudioOwner, true);

            // Room finishes and reveals -> room load releases its own holds, Esc hold stays active.
            Apply(hold.Step(Ptkl01, Ptkl01, true, false, true, false, false, 490, 11.0));
            Assert.That(nativePaused, Is.True, "Esc hold keeps native pause active");
            Assert.That(listenerPaused, Is.True, "Esc hold keeps Unity listener paused");
            Assert.That(nativeAudioPaused, Is.True, "Esc hold keeps native audio paused");

            // Esc releases -> everything resumes.
            audio.Hold(escAudioOwner, false);
            pause.Set(escPauseOwner, false, out bool releaseFlip);
            if (releaseFlip) nativePaused = false;
            Assert.That(nativePaused, Is.False);
            Assert.That(listenerPaused, Is.False);
            Assert.That(nativeAudioPaused, Is.False);
        }

        /// <summary>Lane B190: the owner's build-104 battle at ×2 (mihn00_b) engaged the room-load hold six times in a
        /// row, 23, 32, 11, 10, 10 and 10 ms, and each paused the whole mix: the intro music cut out six times. Short holds
        /// now hold only the game's update; the sound plays on.</summary>
        [Test]
        public void ABattleLoadsShortHoldsLeaveTheMusicPlaying()
        {
            int pauses = 0, resumes = 0;
            bool paused = false;
            var audio = new DeferredAudioHold(on => { paused = on; if (on) pauses++; else resumes++; });
            double t = 100;
            foreach (double ms in new[] { 23.0, 32, 11, 10, 10, 10 })
            {
                audio.Begin(t);
                for (double f = 0; f <= ms; f += 1000.0 / 60) audio.Tick(t + f / 1000);
                audio.End();
                t += ms / 1000 + 0.05;
            }
            Assert.That(pauses, Is.EqualTo(0), "no fade out under a battle's load");
            Assert.That(resumes, Is.EqualTo(0));
            Assert.That(paused, Is.False);
        }

        [Test]
        public void ALongHoldStillPausesTheSoundAndGivesItBack()
        {
            bool paused = false;
            int calls = 0;
            var audio = new DeferredAudioHold(on => { paused = on; calls++; });
            audio.Begin(10.0);
            Assert.That(audio.Active, Is.True);
            audio.Tick(10.0 + DeferredAudioHold.DelaySeconds - 0.01);
            Assert.That(paused, Is.False, "not before the delay");
            audio.Tick(10.0 + DeferredAudioHold.DelaySeconds);
            Assert.That(paused, Is.True, "a long load (a cold room import) still holds the sound");
            audio.Tick(12.0);
            audio.Begin(12.5);
            Assert.That(calls, Is.EqualTo(1), "paused once, however long, and Begin while active starts nothing new");
            audio.End();
            Assert.That(paused, Is.False);
            Assert.That(audio.Active, Is.False);
            audio.End();
            Assert.That(calls, Is.EqualTo(2), "End when not held gives nothing back twice");
        }

        [Test]
        public void ADeferredHoldSharesTheSoundWithTheEscMenu()
        {
            bool listener = false, native = false;
            var shared = new AudioPauseHolds(on => listener = on, on => { native = on; return true; });
            var room = new PauseHolds.Owner("room load");
            var esc = new PauseHolds.Owner("the Pause row");
            var audio = new DeferredAudioHold(on => shared.Hold(room, on));
            audio.Begin(1.0);
            audio.Tick(1.0 + DeferredAudioHold.DelaySeconds);
            Assert.That(native && listener, Is.True);
            shared.Hold(esc, true);
            audio.End();
            Assert.That(native, Is.True, "the Esc menu keeps the sound held");
            shared.Hold(esc, false);
            Assert.That(native || listener, Is.False);
        }

        [Test]
        public void NativePausesCountsOnlyActualNativePausesIncludingSyncNative()
        {
            bool bridgeReady = false, listener = false, native = false;
            var shared = new AudioPauseHolds(
                on => listener = on,
                on => { if (on && !bridgeReady) return false; native = on; return true; });
            var owner = new PauseHolds.Owner("room load");

            // Bridge not ready yet: Hold does not pause native and must not count a native pause.
            shared.Hold(owner, true);
            Assert.That(listener, Is.True);
            Assert.That(native, Is.False);
            Assert.That(shared.NativePauses, Is.EqualTo(0));

            // Releasing before the bridge starts still leaves NativePauses at 0.
            shared.Hold(owner, false);
            Assert.That(shared.NativePauses, Is.EqualTo(0));

            // Hold before bridge starts, then SyncNative once bridge is ready -> counted exactly once.
            shared.Hold(owner, true);
            Assert.That(shared.NativePauses, Is.EqualTo(0));
            bridgeReady = true;
            shared.SyncNative();
            Assert.That(native, Is.True);
            Assert.That(shared.NativePauses, Is.EqualTo(1));
            shared.SyncNative();
            Assert.That(shared.NativePauses, Is.EqualTo(1), "SyncNative is idempotent once native is held");
            shared.Hold(owner, false);
            Assert.That(native, Is.False);
        }

        [Test]
        public void OverlappingDeferredAndImmediateHoldsStayBalancedAndRejectNonFiniteDelay()
        {
            bool listener = false, native = false;
            var shared = new AudioPauseHolds(on => listener = on, on => { native = on; return true; });
            var roomOwner = new PauseHolds.Owner("room load");
            var foliageOwner = new PauseHolds.Owner("foliage reveal");
            var escOwner = new PauseHolds.Owner("the Esc menu");
            var minOwner = new PauseHolds.Owner("Pause while minimized");

            // Non-finite / negative delays fall back to DelaySeconds; delay 0 pauses immediately on Begin.
            var infHold = new DeferredAudioHold(on => shared.Hold(roomOwner, on), double.PositiveInfinity);
            infHold.Begin(1.0);
            infHold.Tick(1.0 + DeferredAudioHold.DelaySeconds);
            Assert.That(infHold.Held, Is.True, "Infinity falls back to DelaySeconds instead of disabling pause");
            infHold.End();
            Assert.That(shared.Held, Is.False);

            var zeroHold = new DeferredAudioHold(on => shared.Hold(roomOwner, on), 0.0);
            zeroHold.Begin(2.0);
            Assert.That(zeroHold.Held && native, Is.True, "delay=0 pauses on Begin");
            zeroHold.End();
            Assert.That(native, Is.False);

            // All four owners overlap: room load, foliage reveal, Esc, minimize.
            var room = new DeferredAudioHold(on => shared.Hold(roomOwner, on));
            var foliage = new DeferredAudioHold(on => shared.Hold(foliageOwner, on));
            room.Begin(10.0);
            foliage.Begin(10.05);
            shared.Hold(escOwner, true);
            shared.Hold(minOwner, true);
            Assert.That(native && listener, Is.True);

            // Both deferred holds cross 0.25 s while Esc and minimize already hold.
            room.Tick(10.30);
            foliage.Tick(10.35);
            Assert.That(room.Held && foliage.Held, Is.True);
            Assert.That(shared.Count, Is.EqualTo(4));

            // Room and foliage end: Esc and minimize keep sound paused.
            room.End();
            foliage.End();
            Assert.That(native && listener, Is.True);
            Assert.That(shared.Count, Is.EqualTo(2));

            // Esc ends: minimize still keeps sound paused.
            shared.Hold(escOwner, false);
            Assert.That(native && listener, Is.True);

            // Minimize ends: last holder releases sound cleanly.
            shared.Hold(minOwner, false);
            Assert.That(native || listener || shared.Held, Is.False);
        }

        [Test]
        public void RefusedRevealHoldAfterDirectRoomSwitchReleasesDeferredAudio()
        {
            bool listener = false, native = false;
            var shared = new AudioPauseHolds(on => listener = on, on => { native = on; return true; });
            var revealOwner = new PauseHolds.Owner("foliage reveal");
            var revealAudio = new DeferredAudioHold(on => shared.Hold(revealOwner, on));
            var revealHold = new FFXU.Runtime.Looks.Foliage.FoliageRevealHold();

            // Room A engages reveal hold and crosses DelaySeconds so audio is paused.
            Assert.That(revealHold.Step(Ptkl00, settingUp: true, covered: true, allowed: true, now: 1.0),
                Is.EqualTo(FFXU.Runtime.Looks.Foliage.FoliageRevealHold.Decision.Hold));
            revealAudio.Begin(1.0);
            Assert.That(revealHold.Step(Ptkl00, settingUp: true, covered: true, allowed: true, now: 1.3),
                Is.EqualTo(FFXU.Runtime.Looks.Foliage.FoliageRevealHold.Decision.None));
            revealAudio.Tick(1.3);
            Assert.That(revealAudio.Held && native && listener, Is.True);

            // Direct room switch to Room B returns Hold immediately without an intervening Release.
            Assert.That(revealHold.Step(Ptkl01, settingUp: true, covered: true, allowed: true, now: 1.4),
                Is.EqualTo(FFXU.Runtime.Looks.Foliage.FoliageRevealHold.Decision.Hold));

            // If HoldPause is refused on Room B, ending revealAudio + ForceRelease must unpause sound cleanly.
            revealAudio.End();
            revealHold.ForceRelease(1.4);
            Assert.That(revealHold.Holding, Is.False);
            Assert.That(revealAudio.Held || native || listener || shared.Held, Is.False);
        }

        [Test]
        public void BenchAndShotFlagsDisableSpeculativePrefetchOnly()
        {
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--bench=besaid" }), Is.True);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--shot=/tmp/a.png" }), Is.True);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--map-bench=7" }), Is.True);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--world-frame-times=x.csv" }), Is.True);
            // Review: cost runs and other lanes' benches/shots (not only the --bench/--shot prefixes)
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--host-cost" }), Is.True);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--fx-cost=out" }), Is.True);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--selftest-host-cost" }), Is.True);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--map-shots=dir" }), Is.True);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--look-shot=a.png" }), Is.True);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--intro-fire-bench" }), Is.True);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--load-hold-clip=clip" }), Is.False);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "-logFile", "/tmp/shots/x.log" }), Is.False);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--devsave=7", "--selftest-load-hold" }), Is.False);
            Assert.That(MapPrefetch.IsBenchOrShotArgs(new[] { "FFXUnity", "--loadpack=/tmp/save" }), Is.False);
        }

        [Test]
        public void PngDecoderUploadsToMipmappedLinearTexture2DAndMatchesImageConversion()
        {
            const int w = 13, h = 9;
            var src = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            var expected = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    expected[y * w + x] = new Color32(
                        (byte)((x * 19 + y * 7) & 0xFF),
                        (byte)((x * 5 + y * 29) & 0xFF),
                        (byte)(((x ^ y) * 37) & 0xFF),
                        (byte)((x + y) % 3 == 0 ? 128 : 255));
                }
            }
            src.SetPixels32(expected);
            src.Apply(false, false);
            byte[] png = src.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(src);

            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(png, out int dw, out int dh, out byte[] rgba), Is.True);
            Assert.That(dw, Is.EqualTo(w));
            Assert.That(dh, Is.EqualTo(h));

            // Exercise the exact Texture2D mipmapped linear upload path used by ClassicTextureLoader.
            var flags = TextureCreationFlags.DontUploadUponCreate | TextureCreationFlags.DontInitializePixels | TextureCreationFlags.MipChain;
            var uploaded = new Texture2D(dw, dh, GraphicsFormat.R8G8B8A8_UNorm, flags);
            var refTex = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
            try
            {
                uploaded.SetPixelData(rgba, 0);
                uploaded.Apply(true, false);
                Assert.That(uploaded.mipmapCount, Is.GreaterThan(1));

                Assert.That(ImageConversion.LoadImage(refTex, png, false), Is.True);
                var got = uploaded.GetPixels32(0);
                var want = refTex.GetPixels32(0);
                Assert.That(got.Length, Is.EqualTo(want.Length));
                for (int i = 0; i < want.Length; i++)
                    Assert.That(got[i], Is.EqualTo(want[i]), $"Pixel mismatch at {i}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(uploaded);
                UnityEngine.Object.DestroyImmediate(refTex);
            }
        }

        [Test]
        public void PngDecoderHandlesAllFiveFilterTypesAndMultiIdat()
        {
            const int w = 7, h = 5;
            byte[] topDown = new byte[w * h * 4];
            for (int i = 0; i < topDown.Length; i++) topDown[i] = (byte)((i * 53 + 17) & 0xFF);

            byte[] png = BuildSyntheticPng(w, h, colorType: 6, bpp: 4, topDown, splitIdat: true);
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(png, out int dw, out int dh, out byte[] rgba), Is.True);
            Assert.That(dw, Is.EqualTo(w));
            Assert.That(dh, Is.EqualTo(h));

            int stride = w * 4;
            for (int y = 0; y < h; y++)
            {
                int srcOff = y * stride;
                int dstOff = (h - 1 - y) * stride;
                for (int x = 0; x < stride; x++)
                    Assert.That(rgba[dstOff + x], Is.EqualTo(topDown[srcOff + x]), $"Mismatch at row {y} byte {x}");
            }
        }

        [Test]
        public void PngDecoderHandlesGrayRgbIndexedAndGrayAlphaWithTransparency()
        {
            // Color type 0 (Gray) + tRNS (gray=42 transparent)
            byte[] gray = { 10, 42, 200, 42 };
            byte[] grayPng = BuildSyntheticPng(2, 2, 0, 1, gray, splitIdat: false, trns: new byte[] { 0, 42 });
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(grayPng, out int gw, out int gh, out byte[] gOut), Is.True);
            Assert.That((gw, gh), Is.EqualTo((2, 2)));
            // Bottom row in Unity = top row y=1 of PNG: pixels (200, 42)
            Assert.That(gOut[0..8], Is.EqualTo(new byte[] { 200, 200, 200, 255, 42, 42, 42, 0 }));
            // Top row in Unity = top row y=0 of PNG: pixels (10, 42)
            Assert.That(gOut[8..16], Is.EqualTo(new byte[] { 10, 10, 10, 255, 42, 42, 42, 0 }));

            // Color type 2 (RGB) + tRNS (1,2,3 transparent)
            byte[] rgb = { 1, 2, 3, 9, 8, 7 };
            byte[] rgbPng = BuildSyntheticPng(2, 1, 2, 3, rgb, splitIdat: false, trns: new byte[] { 0, 1, 0, 2, 0, 3 });
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(rgbPng, out _, out _, out byte[] rgbOut), Is.True);
            Assert.That(rgbOut, Is.EqualTo(new byte[] { 1, 2, 3, 0, 9, 8, 7, 255 }));

            // Color type 3 (Indexed) + PLTE + tRNS
            byte[] idx = { 0, 1 };
            byte[] plte = { 10, 20, 30, 40, 50, 60 };
            byte[] idxPng = BuildSyntheticPng(2, 1, 3, 1, idx, splitIdat: false, plte: plte, trns: new byte[] { 77 });
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(idxPng, out _, out _, out byte[] idxOut), Is.True);
            Assert.That(idxOut, Is.EqualTo(new byte[] { 10, 20, 30, 77, 40, 50, 60, 255 }));

            // Color type 4 (Gray + Alpha)
            byte[] ga = { 100, 50, 220, 255 };
            byte[] gaPng = BuildSyntheticPng(2, 1, 4, 2, ga, splitIdat: false);
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(gaPng, out _, out _, out byte[] gaOut), Is.True);
            Assert.That(gaOut, Is.EqualTo(new byte[] { 100, 100, 100, 50, 220, 220, 220, 255 }));
        }

        [Test]
        public void PngDecoderRejectsInvalidOrTruncatedInputsCleanly()
        {
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(Array.Empty<byte>(), out _, out _, out _), Is.False);
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(new byte[40], out _, out _, out _), Is.False);
            byte[] valid = BuildSyntheticPng(4, 4, 6, 4, new byte[4 * 4 * 4], splitIdat: false);
            byte[] truncated = new byte[valid.Length - 16];
            Array.Copy(valid, truncated, truncated.Length);
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(truncated, out _, out _, out _), Is.False);
        }

        private static byte[] BuildSyntheticPng(
            int w, int h, byte colorType, int bpp, byte[] topDown, bool splitIdat,
            byte[]? plte = null, byte[]? trns = null)
        {
            int stride = w * bpp;
            var raw = new byte[(stride + 1) * h];
            for (int y = 0; y < h; y++)
            {
                int filter = y % 5;
                int outOff = y * (stride + 1);
                raw[outOff] = (byte)filter;
                int srcOff = y * stride;
                int prevOff = (y - 1) * stride;
                for (int i = 0; i < stride; i++)
                {
                    byte x = topDown[srcOff + i];
                    int a = i >= bpp ? topDown[srcOff + i - bpp] : 0;
                    int b = y > 0 ? topDown[prevOff + i] : 0;
                    int c = (i >= bpp && y > 0) ? topDown[prevOff + i - bpp] : 0;
                    int pred = filter switch
                    {
                        0 => 0,
                        1 => a,
                        2 => b,
                        3 => (a + b) >> 1,
                        _ => PaethPredict(a, b, c),
                    };
                    raw[outOff + 1 + i] = (byte)((x - pred) & 0xFF);
                }
            }

            byte[] zlib = ZlibCompress(raw);
            using var ms = new MemoryStream();
            ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            var ihdr = new byte[13];
            WriteU32BE(ihdr, 0, (uint)w);
            WriteU32BE(ihdr, 4, (uint)h);
            ihdr[8] = 8; ihdr[9] = colorType;
            WriteChunk(ms, "IHDR", ihdr, 0, ihdr.Length);
            if (plte != null) WriteChunk(ms, "PLTE", plte, 0, plte.Length);
            if (trns != null) WriteChunk(ms, "tRNS", trns, 0, trns.Length);
            if (splitIdat && zlib.Length > 10)
            {
                int mid = zlib.Length / 2;
                WriteChunk(ms, "IDAT", zlib, 0, mid);
                WriteChunk(ms, "IDAT", zlib, mid, zlib.Length - mid);
            }
            else
            {
                WriteChunk(ms, "IDAT", zlib, 0, zlib.Length);
            }
            WriteChunk(ms, "IEND", Array.Empty<byte>(), 0, 0);
            return ms.ToArray();
        }

        private static int PaethPredict(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : (pb <= pc ? b : c);
        }

        private static byte[] ZlibCompress(byte[] data)
        {
            using var ms = new MemoryStream();
            ms.WriteByte(0x78);
            ms.WriteByte(0x9C);
            using (var def = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
                def.Write(data, 0, data.Length);
            uint s1 = 1, s2 = 0;
            for (int i = 0; i < data.Length; i++)
            {
                s1 = (s1 + data[i]) % 65521;
                s2 = (s2 + s1) % 65521;
            }
            uint adler = (s2 << 16) | s1;
            var tail = new byte[4];
            WriteU32BE(tail, 0, adler);
            ms.Write(tail, 0, 4);
            return ms.ToArray();
        }

        private static void WriteChunk(MemoryStream ms, string type, byte[] data, int off, int len)
        {
            var hdr = new byte[8];
            WriteU32BE(hdr, 0, (uint)len);
            for (int i = 0; i < 4; i++) hdr[4 + i] = (byte)type[i];
            ms.Write(hdr, 0, 8);
            if (len > 0) ms.Write(data, off, len);
            ms.Write(new byte[4], 0, 4); // CRC unused by decoder
        }

        private static void WriteU32BE(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24);
            b[o + 1] = (byte)(v >> 16);
            b[o + 2] = (byte)(v >> 8);
            b[o + 3] = (byte)v;
        }
    }
}
