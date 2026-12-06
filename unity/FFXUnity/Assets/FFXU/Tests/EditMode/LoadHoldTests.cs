// FFXU (lane B95, load-hold): EditMode tests for the room-load hold rule, PngDecoder, and MapPrefetch helpers.
#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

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

            // First snapshot after TkInitScene: ef=0, no actors placed yet -> wait one tick for setup.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, now: 10.00),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);

            // Next tick: room initialized (ef>0 / actors placed) while map still imports -> hold engages.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, now: 10.03),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            Assert.That(hold.Holding, Is.True);
            Assert.That(hold.HeldLevel, Is.EqualTo(Ptkl01));

            // Subsequent frames while map and characters finish loading -> stay held (no repeat Hold).
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, now: 12.50),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.True);

            // First shown frame (shownLevel == targetLevel) -> release.
            Assert.That(hold.Step(Ptkl01, Ptkl01, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: false, suppressed: false, now: 13.03),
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
                roomInitialized: true, waitingForAssets: false, suppressed: false, now: 5.0),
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
                roomInitialized: true, waitingForAssets: true, suppressed: false, now: 1.0),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);

            // Map and placed actors are already ready; MayReveal is only waiting on settling -> do not freeze it.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: false, suppressed: false, now: 1.1),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);
        }

        [Test]
        public void FallbackHoldsAfterInitWaitIfRoomNeverSetsEventFrameOrActors()
        {
            var hold = new RoomLoadHold();

            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, now: 20.00),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, now: 20.10),
                Is.EqualTo(RoomLoadHold.Decision.None));

            // After InitWaitSeconds (0.15s), hold engages even for an empty room with ef=0.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: false, waitingForAssets: true, suppressed: false, now: 20.16),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            Assert.That(hold.Holding, Is.True);
        }

        [Test]
        public void LimitReleasesBrokenRoomAndDoesNotReholdUntilNextRoom()
        {
            var hold = new RoomLoadHold(limitSeconds: 5.0);

            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, now: 100.0),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, now: 104.9),
                Is.EqualTo(RoomLoadHold.Decision.None));

            // At the limit, release with TimedOutRelease so a broken room never hangs.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, now: 105.0),
                Is.EqualTo(RoomLoadHold.Decision.TimedOutRelease));
            Assert.That(hold.Holding, Is.False);
            Assert.That(hold.HasTimedOut, Is.True);
            Assert.That(hold.TimedOutFor(Ptkl01), Is.True);
            Assert.That(hold.LastHoldMs, Is.EqualTo(5000.0).Within(1.0));

            // Same broken room must not re-hold.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, now: 106.0),
                Is.EqualTo(RoomLoadHold.Decision.None));
            Assert.That(hold.Holding, Is.False);

            // Moving to a different room clears the timeout and allows normal holding again.
            Assert.That(hold.Step(Bsil00, Ptkl01, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, now: 107.0),
                Is.EqualTo(RoomLoadHold.Decision.Hold));
            Assert.That(hold.Holding, Is.True);
            Assert.That(hold.HasTimedOut, Is.False);
        }

        [Test]
        public void SuppressionReleasesActiveHoldAndBlocksNewHolds()
        {
            var hold = new RoomLoadHold();

            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: false, now: 1.0),
                Is.EqualTo(RoomLoadHold.Decision.Hold));

            // e.g. full-screen movie starts or setup overlay appears -> release immediately.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: true, now: 1.5),
                Is.EqualTo(RoomLoadHold.Decision.Release));
            Assert.That(hold.Holding, Is.False);

            // Stay unheld while suppressed.
            Assert.That(hold.Step(Ptkl01, Ptkl00, isMapLevel: true, gameLoading: false,
                roomInitialized: true, waitingForAssets: true, suppressed: true, now: 2.0),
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
            var roomAudioOwner = new object();
            var escAudioOwner = new object();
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
            Apply(hold.Step(Ptkl01, Ptkl00, true, false, true, true, false, 10.0));
            Assert.That(nativePaused, Is.True);
            Assert.That(listenerPaused, Is.True);
            Assert.That(nativeAudioPaused, Is.True);

            // Esc / minimized hold arrives during room load.
            pause.Set(escPauseOwner, true, out bool escFlip);
            Assert.That(escFlip, Is.False, "already paused by room load");
            audio.Hold(escAudioOwner, true);

            // Room finishes and reveals -> room load releases its own holds, Esc hold stays active.
            Apply(hold.Step(Ptkl01, Ptkl01, true, false, true, false, false, 11.0));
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

        [Test]
        public void EventToLevelMapsEventNamesToClassicLevelPaths()
        {
            Assert.That(MapPrefetch.EventToLevel("pt/ptkl0100"), Is.EqualTo("/map/ptkl/ptkl01/"));
            Assert.That(MapPrefetch.EventToLevel("bsil0200"), Is.EqualTo("/map/bsil/bsil02/"));
            Assert.That(MapPrefetch.EventToLevel("KAMI0100"), Is.EqualTo("/map/kami/kami01/"));
            Assert.That(MapPrefetch.EventToLevel("short"), Is.EqualTo(""));
            Assert.That(MapPrefetch.EventToLevel("bad-name!"), Is.EqualTo(""));
            Assert.That(MapPrefetch.EventToLevel(""), Is.EqualTo(""));
        }

        [Test]
        public void PngDecoderMatchesUnityImageConversionByteForByteOnEncodeToPng()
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
            Assert.That(rgba.Length, Is.EqualTo(w * h * 4));

            var refTex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            Assert.That(ImageConversion.LoadImage(refTex, png, false), Is.True);
            var refPixels = refTex.GetPixels32();
            UnityEngine.Object.DestroyImmediate(refTex);

            for (int i = 0; i < refPixels.Length; i++)
            {
                int o = i * 4;
                Assert.That(rgba[o], Is.EqualTo(refPixels[i].r), $"R mismatch at pixel {i}");
                Assert.That(rgba[o + 1], Is.EqualTo(refPixels[i].g), $"G mismatch at pixel {i}");
                Assert.That(rgba[o + 2], Is.EqualTo(refPixels[i].b), $"B mismatch at pixel {i}");
                Assert.That(rgba[o + 3], Is.EqualTo(refPixels[i].a), $"A mismatch at pixel {i}");
            }
        }

        [Test]
        public void PngDecoderHandlesAllFiveFilterTypesAndMultiIdat()
        {
            const int w = 7, h = 5;
            // Top-down RGBA pixels (5 rows, each encoded with a different PNG filter 0..4).
            byte[] topDown = new byte[w * h * 4];
            for (int i = 0; i < topDown.Length; i++) topDown[i] = (byte)((i * 53 + 17) & 0xFF);

            byte[] png = BuildSyntheticRgbaPng(w, h, topDown, splitIdat: true);
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(png, out int dw, out int dh, out byte[] rgba), Is.True);
            Assert.That(dw, Is.EqualTo(w));
            Assert.That(dh, Is.EqualTo(h));

            // Compare row by row (bottom-up output vs top-down source).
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
        public void PngDecoderRejectsInvalidOrUnsupportedInputsCleanly()
        {
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(Array.Empty<byte>(), out _, out _, out _), Is.False);
            Assert.That(PngDecoder.TryDecodeRgbaBottomUp(new byte[40], out _, out _, out _), Is.False);
        }

        private static byte[] BuildSyntheticRgbaPng(int w, int h, byte[] topDownRgba, bool splitIdat)
        {
            int stride = w * 4;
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
                    byte x = topDownRgba[srcOff + i];
                    int a = i >= 4 ? topDownRgba[srcOff + i - 4] : 0;
                    int b = y > 0 ? topDownRgba[prevOff + i] : 0;
                    int c = (i >= 4 && y > 0) ? topDownRgba[prevOff + i - 4] : 0;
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
            ihdr[8] = 8; ihdr[9] = 6;
            WriteChunk(ms, "IHDR", ihdr, 0, ihdr.Length);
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
