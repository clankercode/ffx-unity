#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class MapFogTests
    {
        // Walks up from Assets/ so the file is found from the main tree and from the Unity mirror
        // (.scratch/unity-mirror/FFXUnity), where a fixed "../../../" lands in .scratch/.
        private static string RepoFile(string relative)
        {
            for (var dir = new DirectoryInfo(Application.dataPath); dir != null; dir = dir.Parent)
            {
                string path = Path.Combine(dir.FullName, relative);
                if (File.Exists(path)) return path;
            }
            throw new FileNotFoundException($"{relative} not found above {Application.dataPath}");
        }

        private static readonly int[] DiamondDx = { 0, -1, 0, 1, -2, -1, 0, 1, 2, -1, 0, 1, 0 };
        private static readonly int[] DiamondDz = { -2, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 2 };

        private static void RevealDiamond(byte[] bitmap, int ix, int iz)
        {
            for (int i = 0; i < DiamondDx.Length; i++)
            {
                int cx = Mathf.Clamp(ix + DiamondDx[i], 0, MapFog.GridSize - 1);
                int cz = Mathf.Clamp(iz + DiamondDz[i], 0, MapFog.GridSize - 1);
                int bit = cz * MapFog.GridSize + cx;
                bitmap[bit >> 3] |= (byte)(1 << (bit & 7));
            }
        }

        [Test]
        public void CellTransformMatchesNativeGuideRevealFormula()
        {
            // Guide_RevealFog (0x0091f420):
            //   ox = mesh[+0x90] * 10.0, oz = mesh[+0xa8] * 10.0
            //   ix = clamp(trunc((x - ox) / 40.0), 0, 63)
            //   iz = clamp(trunc((oz - z) / 40.0), 0, 63)
            float ox = -112.5f * 10f; // -1125
            float oz = 135.25f * 10f; // 1352.5

            // Exact origin -> (0, 0)
            Assert.That(MapFog.WorldToCell(ox, oz, ox, oz), Is.EqualTo((0, 0)));
            // Inside cell (10, 20)
            Assert.That(MapFog.WorldToCell(ox + 10f * 40f + 19.9f, oz - 20f * 40f - 39.9f, ox, oz), Is.EqualTo((10, 20)));
            // Cell boundary (11, 21)
            Assert.That(MapFog.WorldToCell(ox + 11f * 40f, oz - 21f * 40f, ox, oz), Is.EqualTo((11, 21)));
            // Far corner clamped to 63
            Assert.That(MapFog.WorldToCell(ox + 9999f, oz - 9999f, ox, oz), Is.EqualTo((63, 63)));
            // Before origin clamped to 0
            Assert.That(MapFog.WorldToCell(ox - 500f, oz + 500f, ox, oz), Is.EqualTo((0, 0)));
            // Degenerate inputs are safe
            Assert.That(MapFog.WorldToCell(float.NaN, 0f, ox, oz), Is.EqualTo((0, 0)));
            Assert.That(MapFog.WorldToCell(0f, 0f, ox, oz, 0f), Is.EqualTo((0, 0)));
        }

        [Test]
        public void ClassicMaskUnpacksKnownBitmapBitForBit()
        {
            var bmp = new byte[MapFog.BitmapBytes];
            RevealDiamond(bmp, 10, 20);
            var mask = new byte[MapFog.TotalCells];
            MapFog.BuildClassicMask(bmp, mask);

            int lit = 0;
            for (int cz = 0; cz < MapFog.GridSize; cz++)
                for (int cx = 0; cx < MapFog.GridSize; cx++)
                {
                    bool expected = Math.Abs(cx - 10) + Math.Abs(cz - 20) <= 2;
                    byte v = mask[cz * MapFog.GridSize + cx];
                    Assert.That(v, Is.EqualTo(expected ? (byte)255 : (byte)0), $"cell ({cx},{cz})");
                    if (v != 0) lit++;
                }
            Assert.That(lit, Is.EqualTo(13));
        }

        [Test]
        public void RemasteredSmoothMaskIsClearAtCentreZeroFarAwayAndSoftAtEdge()
        {
            var bmp = new byte[MapFog.BitmapBytes];
            RevealDiamond(bmp, 32, 32);
            var smooth = new byte[MapFog.SmoothSize * MapFog.SmoothSize];
            var scratchA = new float[smooth.Length];
            var scratchB = new float[smooth.Length];
            MapFog.BuildSmoothMask(bmp, smooth, scratchA, scratchB);

            // Centre of the revealed diamond (cell 32,32 -> texels 64..65,64..65) must reach full visibility (>= 0.90 smoothstep top).
            byte centre = smooth[64 * MapFog.SmoothSize + 64];
            Assert.That(centre, Is.GreaterThanOrEqualTo(229), "centre of revealed diamond should reach full visibility");

            // Far unrevealed corner must stay 0.
            Assert.That(smooth[0], Is.EqualTo(0));
            Assert.That(smooth[smooth.Length - 1], Is.EqualTo(0));

            // Boundary around the diamond must have smooth intermediate values (not binary 0/255 squares).
            int intermediate = 0;
            for (int i = 0; i < smooth.Length; i++)
                if (smooth[i] > 10 && smooth[i] < 245) intermediate++;
            Assert.That(intermediate, Is.GreaterThan(24), "smooth mask must have a feathered transition band");
        }

        [Test]
        public void NoFogRoomsSkipPassAndToggleOffShowsAll()
        {
            Assert.That(MapFog.ShouldMask(roomHasFog: false, settingEnabled: true), Is.False);
            Assert.That(MapFog.ShouldMask(roomHasFog: false, settingEnabled: false), Is.False);
            Assert.That(MapFog.ShouldMask(roomHasFog: true, settingEnabled: false), Is.False);
            Assert.That(MapFog.ShouldMask(roomHasFog: true, settingEnabled: true), Is.True);

            var bmp = new byte[MapFog.BitmapBytes];
            RevealDiamond(bmp, 5, 5);
            using var renderer = new MapRenderer();
            Assert.That(renderer.FogPassActive, Is.False);
            Assert.That(renderer.FogPassDraws, Is.EqualTo(0));

            // No-fog room: SetFog(false) is a no-op and never activates the fog pass.
            Assert.That(renderer.SetFog(false, false, 0f, 0f, 40f, null, false), Is.False);
            Assert.That(renderer.FogPassActive, Is.False);

            // Fogged room with setting ON activates the fog pass.
            Assert.That(renderer.SetFog(true, false, -500f, 500f, 40f, bmp, true), Is.True);
            Assert.That(renderer.FogPassActive, Is.True);

            // Unchanged call is a no-op.
            Assert.That(renderer.SetFog(true, false, -500f, 500f, 40f, bmp, false), Is.False);

            // Look switch to Classic rebuilds Classic mask and stays active.
            Assert.That(renderer.SetFog(true, true, -500f, 500f, 40f, bmp, false), Is.True);
            Assert.That(renderer.FogPassActive, Is.True);

            // Toggle OFF disables the fog pass immediately.
            Assert.That(renderer.SetFog(false, true, -500f, 500f, 40f, bmp, false), Is.True);
            Assert.That(renderer.FogPassActive, Is.False);
        }

        private static byte ClassicMaskCell(MapRenderer renderer, int cx, int cz)
        {
            var field = typeof(MapRenderer).GetField("_fogClassicTex", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var tex = (Texture2D)field!.GetValue(renderer);
            Assert.That(tex, Is.Not.Null, "classic fog mask texture");
            return tex.GetPixelData<byte>(0)[cz * MapFog.GridSize + cx];
        }

        private static byte SmoothMaskCell(MapRenderer renderer, int cx, int cz)
        {
            var field = typeof(MapRenderer).GetField("_fogSmoothTex", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var tex = (Texture2D)field!.GetValue(renderer);
            Assert.That(tex, Is.Not.Null, "smooth fog mask texture");
            return tex.GetPixelData<byte>(0)[(cz * 2) * MapFog.SmoothSize + (cx * 2)];
        }

        [Test]
        public void RemasteredRevealDoesNotPopInstantlyWhileOldCellsStayShownAndRoomLoadSnaps()
        {
            // B397: initial room load shows existing cells at once, then newly revealed cells start hidden and fade
            // smoothly over ~0.5 s of real time; old cells stay shown; consecutive reveals blend without restarting;
            // save loads (bit losses), toggle-on, and room changes snap immediately; Classic stays instant.
            var before = new byte[MapFog.BitmapBytes];
            RevealDiamond(before, 10, 10);
            using var renderer = new MapRenderer();
            Assert.That(renderer.SetFog(true, false, -500f, 500f, 40f, before, true, now: 10.0), Is.True);
            Assert.That(renderer.FogAnimating, Is.False, "room load must snap without animating");
            Assert.That(SmoothMaskCell(renderer, 10, 10), Is.GreaterThanOrEqualTo(229), "room load shows revealed cells at once");
            Assert.That(SmoothMaskCell(renderer, 35, 35), Is.EqualTo(0));

            // Walk into a new cell at t = 10.0: newly revealed cell starts hidden, old cell stays shown.
            var step1 = (byte[])before.Clone();
            RevealDiamond(step1, 35, 35);
            renderer.SetFog(true, false, -500f, 500f, 40f, step1, true, now: 10.0);
            Assert.That(renderer.FogAnimating, Is.True);
            Assert.That(SmoothMaskCell(renderer, 10, 10), Is.GreaterThanOrEqualTo(229), "old revealed cells stay shown");
            Assert.That(SmoothMaskCell(renderer, 35, 35), Is.LessThan(20), "newly revealed cell must fade in instead of popping to full visibility");

            // Halfway through the 0.5 s reveal (t = 10.25): cell (35,35) is mid-fade, old cell stays full.
            Assert.That(renderer.TickFog(10.25), Is.True);
            byte mid1 = SmoothMaskCell(renderer, 35, 35);
            Assert.That(mid1, Is.GreaterThan(40).And.LessThan(215), $"mid-fade cell should be intermediate, got {mid1}");
            Assert.That(SmoothMaskCell(renderer, 10, 10), Is.GreaterThanOrEqualTo(229));

            // Consecutive reveal mid-fade (t = 10.25): add (50,50). Cell (35,35) must NOT restart!
            var step2 = (byte[])step1.Clone();
            RevealDiamond(step2, 50, 50);
            renderer.SetFog(true, false, -500f, 500f, 40f, step2, true, now: 10.25);
            Assert.That(SmoothMaskCell(renderer, 35, 35), Is.GreaterThanOrEqualTo(mid1 - 1), "earlier reveal must not restart");
            Assert.That(SmoothMaskCell(renderer, 50, 50), Is.LessThan(20), "second reveal starts hidden");

            // At t = 10.55 (0.55 s after step1, 0.30 s after step2): step1 is fully shown, step2 is mid-fade.
            Assert.That(renderer.TickFog(10.55), Is.True);
            Assert.That(SmoothMaskCell(renderer, 35, 35), Is.GreaterThanOrEqualTo(229), "first reveal finished on its original schedule");
            byte mid2 = SmoothMaskCell(renderer, 50, 50);
            Assert.That(mid2, Is.GreaterThan(40).And.LessThan(225), $"second reveal should still be fading at +0.30 s, got {mid2}");
            Assert.That(renderer.FogAnimating, Is.True);

            // At t = 10.80 (0.55 s after step2): second reveal finishes and animation settles to a no-op.
            Assert.That(renderer.TickFog(10.80), Is.True);
            Assert.That(SmoothMaskCell(renderer, 50, 50), Is.GreaterThanOrEqualTo(229));
            Assert.That(renderer.FogAnimating, Is.False);
            Assert.That(renderer.TickFog(11.00), Is.False, "settled TickFog must do no work");

            // Save load in the same room (loses bits revealed after save): must snap immediately without fading.
            Assert.That(renderer.SetFog(true, false, -500f, 500f, 40f, before, true, now: 12.0), Is.True);
            Assert.That(renderer.FogAnimating, Is.False, "save load losing bits must snap");
            Assert.That(SmoothMaskCell(renderer, 35, 35), Is.EqualTo(0));
            Assert.That(SmoothMaskCell(renderer, 10, 10), Is.GreaterThanOrEqualTo(229));

            // Toggling fog off and back on shows current state at once (no fade from black).
            renderer.SetFog(false, false, -500f, 500f, 40f, step2, false, now: 13.0);
            Assert.That(renderer.SetFog(true, false, -500f, 500f, 40f, step2, false, now: 13.1), Is.True);
            Assert.That(renderer.FogAnimating, Is.False, "switching fog setting on must snap");
            Assert.That(SmoothMaskCell(renderer, 50, 50), Is.GreaterThanOrEqualTo(229));

            // Classic stays instant (matches the game's rcbgGuideUpdateWalk).
            Assert.That(renderer.SetFog(true, true, -500f, 500f, 40f, before, true, now: 14.0), Is.True);
            Assert.That(renderer.FogAnimating, Is.False);
            Assert.That(renderer.SetFog(true, true, -500f, 500f, 40f, step1, true, now: 14.1), Is.True);
            Assert.That(renderer.FogAnimating, Is.False);
            Assert.That(ClassicMaskCell(renderer, 35, 35), Is.EqualTo(255), "Classic reveal must stay instant");
        }

        [Test]
        public void FogRevealAnimatorAllocatesZeroBytesPerFrameAndWhenSettled()
        {
            var before = new byte[MapFog.BitmapBytes];
            RevealDiamond(before, 10, 10);
            var after = (byte[])before.Clone();
            RevealDiamond(after, 25, 25);
            var bytes = new byte[MapFog.SmoothSize * MapFog.SmoothSize];
            var state = new MapFogRevealState();

            // Warm once
            state.ApplyBitmap(before, 0.0, bytes, snap: true);
            state.ApplyBitmap(after, 1.0, bytes, snap: false);
            state.Tick(1.1, bytes);

            Assert.That(Allocations.Least(() =>
            {
                state.ApplyBitmap(before, 2.0, bytes, snap: true);
                state.ApplyBitmap(after, 3.0, bytes, snap: false);
                state.Tick(3.15, bytes);
                state.Tick(3.30, bytes);
                state.Tick(3.60, bytes);
                state.Tick(4.00, bytes); // settled no-op
            }), Is.Zero, "MapFogRevealState must allocate 0 bytes across apply, active ticks, and settled ticks");
        }

        [Test]
        public void AlreadyRevealedEdgeMarkerStaysAtFullAlphaWhileNewCellFadesIn()
        {
            // Regression caught on live sins02 60 fps clip: an already-revealed exit diamond on the blurred boundary
            // of the initial revealed diamond must stay at alpha 1.0 when a new cell starts revealing elsewhere.
            var before = new byte[MapFog.BitmapBytes];
            RevealDiamond(before, 10, 10);
            var after = (byte[])before.Clone();
            RevealDiamond(after, 35, 35);

            using var renderer = new MapRenderer();
            float ox = -500f, oz = 500f, cell = 40f;
            renderer.SetFog(true, false, ox, oz, cell, before, true, now: 10.0);
            renderer.SetFog(true, false, ox, oz, cell, after, true, now: 11.0);
            Assert.That(renderer.FogAnimating, Is.True);

            // Outer edge of the already-revealed diamond (cell 10, 8): must stay at 1.0 throughout the new reveal.
            var edgeOld = new Vector3(ox + 10.5f * cell, 0f, oz - 8.5f * cell);
            // Newly revealed cell (35, 35): fades 0 -> mid -> 1 over 0.5 s.
            var newPos = new Vector3(ox + 35.5f * cell, 0f, oz - 35.5f * cell);

            Assert.That(renderer.SampleFogMarkerAlpha(edgeOld, 11.0), Is.EqualTo(1f), "already-revealed edge marker must not dip at t=0");
            Assert.That(renderer.SampleFogMarkerAlpha(newPos, 11.0), Is.LessThan(0.05f), "brand-new marker starts hidden");
            Assert.That(renderer.SampleFogMarkerAlpha(edgeOld, 11.25), Is.EqualTo(1f), "already-revealed edge marker must not dip mid-fade");
            Assert.That(renderer.SampleFogMarkerAlpha(newPos, 11.25), Is.InRange(0.35f, 0.65f), "brand-new marker is mid-fade at +0.25 s");
            renderer.TickFog(11.6);
            Assert.That(renderer.FogAnimating, Is.False);
            Assert.That(renderer.SampleFogMarkerAlpha(newPos, 11.6), Is.EqualTo(1f));
        }

        [Test]
        public void AdjacentWalkingRevealDoesNotRestartOrStallEarlierCells()
        {
            // Review B397: revealing an adjacent cell (within the 3-cell Gaussian blur radius, as happens on every
            // walking step at x1 and x4) must NOT restart or stretch the reveal schedule of cells already fading,
            // and settled bytes must match MapFog.BuildSmoothMask bit-for-bit.
            var start = new byte[MapFog.BitmapBytes];
            RevealDiamond(start, 10, 10);

            var step1 = (byte[])start.Clone();
            int bitA = 20 * MapFog.GridSize + 20;
            step1[bitA >> 3] |= (byte)(1 << (bitA & 7));

            var step2 = (byte[])step1.Clone();
            int bitB = 20 * MapFog.GridSize + 21; // immediately east of (20, 20)
            step2[bitB >> 3] |= (byte)(1 << (bitB & 7));

            var refStep1 = new byte[MapFog.SmoothSize * MapFog.SmoothSize];
            var refStep2 = new byte[MapFog.SmoothSize * MapFog.SmoothSize];
            var scratchA = new float[refStep1.Length];
            var scratchB = new float[refStep1.Length];
            MapFog.BuildSmoothMask(step1, refStep1, scratchA, scratchB);
            MapFog.BuildSmoothMask(step2, refStep2, scratchA, scratchB);

            int idxA = (20 * 2) * MapFog.SmoothSize + (20 * 2);
            byte refA = refStep1[idxA];

            var state = new MapFogRevealState(0.5f);
            var outBytes = new byte[MapFog.SmoothSize * MapFog.SmoothSize];
            state.ApplyBitmap(start, 10.0, outBytes, snap: true);

            // Reveal cell (20, 20) at t = 10.0.
            state.ApplyBitmap(step1, 10.0, outBytes, snap: false);
            Assert.That(state.IsAnimating, Is.True);
            Assert.That(outBytes[idxA], Is.EqualTo(0));

            // Halfway through (20, 20)'s fade (t = 10.25), walk east and reveal adjacent cell (21, 20).
            state.Tick(10.25, outBytes);
            state.ApplyBitmap(step2, 10.25, outBytes, snap: false);

            // At t = 10.30 (0.30 s after A revealed, 0.05 s after B): A must keep advancing on its original t=10.0
            // smoothstep curve (>= Ease(0.6) * refA), not stall at Ease(0.1) from a restarted timer.
            state.Tick(10.30, outBytes);
            int minAt030 = Mathf.RoundToInt(refA * MapFogRevealState.Ease(0.6f)) - 2;
            Assert.That((int)outBytes[idxA], Is.GreaterThanOrEqualTo(minAt030),
                $"cell (20,20) stalled when adjacent cell (21,20) revealed (got {outBytes[idxA]}, expected >= {minAt030})");

            // At t = 10.50 (exact 0.50 s after A revealed): A's own contribution is complete (>= refA).
            state.Tick(10.50, outBytes);
            Assert.That(outBytes[idxA], Is.GreaterThanOrEqualTo(refA),
                $"cell (20,20) did not finish on its original 0.5 s schedule (got {outBytes[idxA]}, refAlone={refA})");
            Assert.That(state.IsAnimating, Is.True, "cell (21,20) is still halfway through its fade");

            // At t = 10.75 (0.50 s after B revealed): animation settles and matches BuildSmoothMask bit-for-bit.
            state.Tick(10.75, outBytes);
            Assert.That(state.IsAnimating, Is.False);
            Assert.That(state.Tick(11.00, outBytes), Is.False, "settled Tick must do no work");
            for (int i = 0; i < outBytes.Length; i++)
                Assert.That(outBytes[i], Is.EqualTo(refStep2[i]), $"settled byte mismatch at texel {i}");
        }

        [Test]
        public void BrandNewMarkerAdjacentToRevealedCellFadesInFromZero()
        {
            // Review B397: when walking into an adjacent cell, the previous cell's Gaussian blur already bleeds >0.05
            // into the unrevealed neighbour; a marker newly discovered in that adjacent cell must still fade 0 -> 1
            // instead of popping immediately at alpha 1.0, while the already-revealed edge marker stays at 1.0.
            var before = new byte[MapFog.BitmapBytes];
            RevealDiamond(before, 10, 10); // reveals up to (12, 10); (13, 10) is unrevealed but receives blur bleed
            var after = (byte[])before.Clone();
            RevealDiamond(after, 11, 10);  // reveals (13, 10) right next to (12, 10)

            using var renderer = new MapRenderer();
            float ox = -500f, oz = 500f, cell = 40f;
            renderer.SetFog(true, false, ox, oz, cell, before, true, now: 10.0);
            renderer.SetFog(true, false, ox, oz, cell, after, true, now: 11.0);
            Assert.That(renderer.FogAnimating, Is.True);

            var edgeOld = new Vector3(ox + 12.5f * cell, 0f, oz - 10.5f * cell);
            var adjacentNew = new Vector3(ox + 13.5f * cell, 0f, oz - 10.5f * cell);

            Assert.That(renderer.SampleFogMarkerAlpha(edgeOld, 11.0), Is.EqualTo(1f), "already-revealed edge marker stays opaque");
            Assert.That(renderer.SampleFogMarkerAlpha(adjacentNew, 11.0), Is.LessThan(0.05f), "newly revealed adjacent marker must start hidden");
            Assert.That(renderer.SampleFogMarkerAlpha(edgeOld, 11.25), Is.EqualTo(1f), "already-revealed edge marker stays opaque mid-fade");
            Assert.That(renderer.SampleFogMarkerAlpha(adjacentNew, 11.25), Is.InRange(0.35f, 0.65f), "newly revealed adjacent marker is mid-fade at +0.25 s");
            renderer.TickFog(11.6);
            Assert.That(renderer.FogAnimating, Is.False);
            Assert.That(renderer.SampleFogMarkerAlpha(adjacentNew, 11.6), Is.EqualTo(1f));
        }

        [Test]
        public void TickFogBumpsFogUiRevisionWhenAnimationSettlesWithoutByteChange()
        {
            // Review B397: near the top of cubic smoothstep (e.g. u = 0.98 -> Ease = 0.9988 -> R8 255), all mask bytes
            // can already equal their final quantized values before the animation timer expires. When the next tick
            // finishes the animation without changing a byte, FogUiRevision must still increment so Esc-menu stills
            // redraw any marker whose alpha was still slightly below 1.0.
            var go = new GameObject("MapFog TickFog settle test");
            MapRenderer? renderer = null;
            try
            {
                var view = go.AddComponent<MapView>();
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                renderer = new MapRenderer();
                typeof(MapView).GetField("_renderer", any)!.SetValue(view, renderer);
                var tickFog = typeof(MapView).GetMethod("TickFog", any)!;

                var before = new byte[MapFog.BitmapBytes];
                RevealDiamond(before, 10, 10);
                var after = (byte[])before.Clone();
                RevealDiamond(after, 35, 35);

                renderer.SetFog(true, false, -500f, 500f, 40f, before, true, now: 10.0);
                renderer.SetFog(true, false, -500f, 500f, 40f, after, true, now: 11.0);
                // Advance to u = 0.999 (Ease(0.999) = 0.999997 -> every texel already quantizes to its final byte).
                tickFog.Invoke(view, new object[] { 11.4995 });
                Assert.That(view.FogAnimating, Is.True, "animation should still be active just before 0.5 s");
                int revBeforeSettle = view.FogUiRevision;

                // Advance past 0.5 s: animation settles to false even though no R8 byte changed.
                tickFog.Invoke(view, new object[] { 11.55 });
                Assert.That(view.FogAnimating, Is.False);
                Assert.That(view.FogUiRevision, Is.GreaterThan(revBeforeSettle),
                    "settling from FogAnimating=true to false must bump FogUiRevision even when no mask byte changed");
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void NotifyFogSettingChangedKeepsSnapPendingWhileRoomNotReadyOrEmpty()
        {
            // Review B397: toggling or polling fog while the room is still loading (_roomReady == false) or before
            // Guide_RevealFog reveals any cells (_fogRevealedBits == 0) must keep _fogSnapNext true so the room's
            // initial reveal snaps immediately instead of fading in from black.
            var go = new GameObject("MapFog snap guard test");
            MapRenderer? renderer = null;
            try
            {
                var view = go.AddComponent<MapView>();
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                renderer = new MapRenderer();
                typeof(MapView).GetField("_renderer", any)!.SetValue(view, renderer);
                typeof(MapView).GetField("_fogRoomActive", any)!.SetValue(view, true);
                typeof(MapView).GetField("_roomReady", any)!.SetValue(view, false);
                typeof(MapView).GetField("_fogRevealedBits", any)!.SetValue(view, 0);

                view.NotifyFogSettingChanged();
                bool snapNext = (bool)typeof(MapView).GetField("_fogSnapNext", any)!.GetValue(view);
                Assert.That(snapNext, Is.True, "_fogSnapNext must stay true until room is ready and initial bits are revealed");
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void RoomLoadWithZeroInitialBitsAndMidLoadPollsSnapsFirstReveal()
        {
            // Review B397: on room entry, native guide+0x70 can report active=1 with 0 bits while the room is loading
            // (or before the first Guide_RevealFog tick), and Lua ffxu.map.fog() may poll before MapView.Tick runs.
            // The player's initial reveal must snap at once (no fade from black) while subsequent walking animates,
            // and a same-room save load that gains bits during loading must also snap immediately.
            var go = new GameObject("MapFog room load snap test");
            MapRenderer? renderer = null;
            try
            {
                var view = go.AddComponent<MapView>();
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                renderer = new MapRenderer();
                typeof(MapView).GetField("_renderer", any)!.SetValue(view, renderer);
                var bitmap = (byte[])typeof(MapView).GetField("_fogBitmap", any)!.GetValue(view);
                var roomReadyField = typeof(MapView).GetField("_roomReady", any)!;

                FFXU.Interop.FfxGame.MapFogInfo MakeInfo(uint gen, uint bits) => new()
                {
                    Generation = gen,
                    Active = 1,
                    Changed = 1,
                    RevealedBits = bits,
                    OriginX = -500f,
                    OriginZ = 500f,
                    CellSize = 40f,
                    GridSize = 64,
                };

                // Frame 1: room still loading, guide attached with 0 revealed bits.
                Array.Clear(bitmap, 0, bitmap.Length);
                roomReadyField.SetValue(view, false);
                var info0 = MakeInfo(1, 0);
                view.ApplyPolledFog(in info0, loading: true, now: 10.0);
                Assert.That(view.FogAnimating, Is.False);

                // Frame 2: room ready, first Guide_RevealFog tick reveals initial diamond around (10,10). Must SNAP.
                RevealDiamond(bitmap, 10, 10);
                roomReadyField.SetValue(view, true);
                var info1 = MakeInfo(2, 13);
                view.ApplyPolledFog(in info1, loading: false, now: 10.05);
                Assert.That(view.FogAnimating, Is.False, "initial reveal on room load must snap, not fade from black");
                Assert.That(SmoothMaskCell(renderer, 10, 10), Is.GreaterThanOrEqualTo(229));

                // Frame 3: player walks into (25,25). Must ANIMATE smoothly.
                RevealDiamond(bitmap, 25, 25);
                var info2 = MakeInfo(3, 26);
                view.ApplyPolledFog(in info2, loading: false, now: 10.50);
                Assert.That(view.FogAnimating, Is.True, "first walking reveal after room load must animate");
                Assert.That(SmoothMaskCell(renderer, 25, 25), Is.LessThan(20));

                // Frame 4: same-room save load gaining bits while loading=true. Must SNAP immediately.
                RevealDiamond(bitmap, 45, 45);
                var info3 = MakeInfo(4, 39);
                view.ApplyPolledFog(in info3, loading: true, now: 10.60);
                Assert.That(view.FogAnimating, Is.False, "same-room save load gaining bits must snap immediately");
                Assert.That(SmoothMaskCell(renderer, 45, 45), Is.GreaterThanOrEqualTo(229));
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void MaskRebuildsWhenBitsChangedWhileFogWasOff()
        {
            // Review B371: bits the game revealed (or another fog room's bitmap) while Fog of war was off must show
            // when it is turned back on; the mask must not be the one built before it was turned off.
            var before = new byte[MapFog.BitmapBytes];
            RevealDiamond(before, 5, 5);
            using var renderer = new MapRenderer();
            Assert.That(renderer.SetFog(true, true, -500f, 500f, 40f, before, true), Is.True);
            Assert.That(ClassicMaskCell(renderer, 30, 30), Is.EqualTo(0));

            // Off: PollFog still hands the renderer each changed bitmap (maskOn false, bitmapChanged true).
            var walked = (byte[])before.Clone();
            RevealDiamond(walked, 30, 30);
            renderer.SetFog(false, true, -500f, 500f, 40f, walked, true);
            Assert.That(renderer.FogPassActive, Is.False);

            // On again with nothing new from the game this frame (NotifyFogSettingChanged passes bitmapChanged false).
            Assert.That(renderer.SetFog(true, true, -500f, 500f, 40f, walked, false), Is.True);
            Assert.That(ClassicMaskCell(renderer, 30, 30), Is.EqualTo(255), "cell walked while fog was off must be revealed");

            // A room change clears the fog (SetFog(false, ..., null)); the next fog room's first bitmap must replace the mask.
            renderer.SetFog(false, true, 0f, 0f, 40f, null, false);
            var other = new byte[MapFog.BitmapBytes];
            RevealDiamond(other, 50, 50);
            Assert.That(renderer.SetFog(true, true, -500f, 500f, 40f, other, false), Is.True);
            Assert.That(ClassicMaskCell(renderer, 30, 30), Is.EqualTo(0), "previous room's reveal must not leak into the next room");
            Assert.That(ClassicMaskCell(renderer, 50, 50), Is.EqualTo(255));
        }

        [Test]
        public void MapViewIsFogRevealedUsesWorldThenOrigin()
        {
            // Review B371: MapView.IsFogRevealed passed (origin, cell, world) into IsWorldRevealed(world, origin, cell).
            var go = new GameObject("MapFog IsFogRevealed test");
            try
            {
                var view = go.AddComponent<MapView>();
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var bitmap = (byte[])typeof(MapView).GetField("_fogBitmap", any)!.GetValue(view);
                Array.Clear(bitmap, 0, bitmap.Length);
                RevealDiamond(bitmap, 10, 20);
                typeof(MapView).GetField("_fogRoomActive", any)!.SetValue(view, true);
                typeof(MapView).GetField("_fogOriginX", any)!.SetValue(view, -1125f);
                typeof(MapView).GetField("_fogOriginZ", any)!.SetValue(view, 1352.5f);
                typeof(MapView).GetField("_fogCellSize", any)!.SetValue(view, 40f);

                var inside = new Vector3(-1125f + 10.5f * 40f, 0f, 1352.5f - 20.5f * 40f);
                var outside = new Vector3(-1125f + 40.5f * 40f, 0f, 1352.5f - 50.5f * 40f);
                Assert.That(view.IsFogRevealed(inside), Is.True);
                Assert.That(view.IsFogRevealed(outside), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void FogInfoLayoutMatchesNativeHeader()
        {
            // ffxu_map_fog_info in ffx_unity_map.h: 8 four-byte fields, 32 bytes.
            Assert.That(System.Runtime.InteropServices.Marshal.SizeOf<FFXU.Interop.FfxGame.MapFogInfo>(), Is.EqualTo(32));
            string[] order = { "Generation", "Active", "Changed", "RevealedBits", "OriginX", "OriginZ", "CellSize", "GridSize" };
            for (int i = 0; i < order.Length; i++)
                Assert.That((int)System.Runtime.InteropServices.Marshal.OffsetOf<FFXU.Interop.FfxGame.MapFogInfo>(order[i]), Is.EqualTo(i * 4), order[i]);
        }

        [Test]
        public void MarkersFollowFogRulesAndAlwaysShowPlayerAndDestination()
        {
            var bmp = new byte[MapFog.BitmapBytes];
            float ox = -200f, oz = 200f;
            RevealDiamond(bmp, 5, 5); // reveals around (0, 0)
            var revealedPos = new Vector3(ox + 5.5f * 40f, 0f, oz - 5.5f * 40f);
            var hiddenPos = new Vector3(ox + 30.5f * 40f, 0f, oz - 30.5f * 40f);

            // Player, Destination, Party and Ping always show even in completely unrevealed cells.
            var empty = new byte[MapFog.BitmapBytes];
            Assert.That(MapFog.ShowsMarker(true, empty, ox, oz, 40f, MarkerKind.Player, hiddenPos), Is.True);
            Assert.That(MapFog.ShowsMarker(true, empty, ox, oz, 40f, MarkerKind.Destination, hiddenPos), Is.True);
            Assert.That(MapFog.ShowsMarker(true, empty, ox, oz, 40f, MarkerKind.Party, hiddenPos), Is.True);
            Assert.That(MapFog.ShowsMarker(true, empty, ox, oz, 40f, MarkerKind.Ping, hiddenPos), Is.True);

            // Discovery markers hide in unrevealed cells and show in revealed cells.
            foreach (var kind in new[] { MarkerKind.Chest, MarkerKind.OpenedChest, MarkerKind.Primer, MarkerKind.Exit, MarkerKind.SaveSphere, MarkerKind.Person, MarkerKind.Creature })
            {
                Assert.That(MapFog.ShowsMarker(true, bmp, ox, oz, 40f, kind, hiddenPos), Is.False, $"{kind} should hide in unrevealed cell");
                Assert.That(MapFog.ShowsMarker(true, bmp, ox, oz, 40f, kind, revealedPos), Is.True, $"{kind} should show in revealed cell");
                // Toggle off / no-fog shows all markers.
                Assert.That(MapFog.ShowsMarker(false, empty, ox, oz, 40f, kind, hiddenPos), Is.True, $"{kind} should show when fog is off");
            }
        }

        [Test]
        public void WalkableRevealedShareComputesRatioOverWalkableFloorOnly()
        {
            // Two walkable triangles covering a 2x2 block of 40-unit cells at (0..80, 0..-80) -> cells (0..1, 0..1) = 4 cells.
            // Plus one non-walkable triangle (colour.r = 255) far away that must be ignored.
            var verts = new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(80f, 0f, 0f), new Vector3(80f, 0f, -80f), new Vector3(0f, 0f, -80f),
                new Vector3(400f, 0f, -400f), new Vector3(440f, 0f, -400f), new Vector3(440f, 0f, -440f),
            };
            var cols = new[]
            {
                new Color32(0, 255, 0, 255), new Color32(0, 255, 0, 255), new Color32(0, 255, 0, 255), new Color32(0, 255, 0, 255),
                new Color32(255, 0, 0, 255), new Color32(255, 0, 0, 255), new Color32(255, 0, 0, 255),
            };
            var indices = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6 };
            var walk = new WalkGeometry
            {
                FloorVertices = verts,
                FloorColours = cols,
                FloorIndices = indices,
            };

            var mask = new ulong[MapFog.GridSize];
            int total = MapFog.BuildWalkableCellMask(walk, 0f, 0f, 40f, mask);
            Assert.That(total, Is.EqualTo(4));

            var bmp = new byte[MapFog.BitmapBytes];
            // Reveal 2 of the 4 walkable cells plus 1 non-walkable cell far away.
            bmp[0] = 0b0000_0011; // (0,0) and (1,0)
            bmp[10 * 8] = 1;      // (0,10) outside walkable floor
            int walkableRev = MapFog.CountWalkableRevealed(bmp, mask);
            Assert.That(walkableRev, Is.EqualTo(2));
            Assert.That(MapFog.RevealedShare(true, 3, walkableRev, total), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(MapFog.RevealedShare(false, 0, 0, total), Is.EqualTo(1f));
        }

        [Test]
        public void MapSettingsDefaultsFogOnAndHonoursCliOverrides()
        {
            var s = new MapSettings();
            Assert.That(s.FogOfWar, Is.True);
            Assert.That(s.WithOverrides(k => k == "minimap-fog" ? "off" : null).FogOfWar, Is.False);
            Assert.That(s.WithOverrides(k => k == "minimap-fog" ? "on" : null).FogOfWar, Is.True);
            Assert.That(s.WithOverrides(_ => null).FogOfWar, Is.True);
        }

        [Test]
        public void FogOfWarSurvivesSaveAndLoad()
        {
            // Lane B377 (the B371 review's follow-up c): the player's choice is in settings.json and comes back on load
            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ffxu-fog-of-war-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                Assert.That(UserSettings.Load(dir).Minimap.FogOfWar, Is.True, "no settings file yet: on");
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"Master\":0.8}");
                Assert.That(UserSettings.Load(dir).Minimap.FogOfWar, Is.True, "a settings file from before the setting: on");
                var settings = new UserSettings();
                settings.Minimap.FogOfWar = false;
                settings.Save(dir);
                Assert.That(UserSettings.Load(dir).Minimap.FogOfWar, Is.False, "off, after a save and a load");
                settings.Minimap.FogOfWar = true;
                settings.Save(dir);
                Assert.That(UserSettings.Load(dir).Minimap.FogOfWar, Is.True, "on again, after a save and a load");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void OptionsPanelInterfacePageHasFogOfWarToggleAndHonoursCliPin()
        {
            bool savedBefore = UserSettings.Current.Minimap.FogOfWar;
            GameObject? host = null;
            PauseView? view = null;
            PauseView? pinnedView = null;
            try
            {
                OptionsPanel.MapFogArgForTest = null;
                UserSettings.Current.Minimap.FogOfWar = true;
                host = new GameObject("MapFog OptionsPanel test");
                var ui = host.AddComponent<Ui>();
                var root = new VisualElement();
                view = new PauseView(root, ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.InterfacePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Minimap: fog of war", out string before), Is.True);
                Assert.That(before, Does.Contain("On"));
                Assert.That(before, Does.Not.Contain("(command line)"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.InterfacePage, "Minimap: fog of war", out _, out bool greyBefore), Is.True);
                Assert.That(greyBefore, Is.False);
                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Minimap: room number", out _), Is.True);

                // Lane B406: every Interface row has a description now, so the label is found by its name.
                var desc = root.Q<Label>("desc-minimap:-fog-of-war");
                Assert.That(desc, Is.Not.Null, "Minimap: fog of war must render a .pc-setting-desc description label");
                Assert.That(desc!.ClassListContains("pc-setting-desc"), Is.True);
                Assert.That(desc!.text, Is.EqualTo("Only inside Sin and the Omega Ruins: hides the parts of the map you haven't walked yet."));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Minimap: fog of war", -1), Is.True);
                Assert.That(UserSettings.Current.Minimap.FogOfWar, Is.False);
                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Minimap: fog of war", out string afterOff), Is.True);
                Assert.That(afterOff, Does.Contain("Off"));

                // CLI pin greys out the row and refuses toggling.
                OptionsPanel.MapFogArgForTest = "off";
                UserSettings.Current.Minimap.FogOfWar = true;
                pinnedView = new PauseView(new VisualElement(), ui);
                pinnedView.OpenForTest();
                var pinned = pinnedView.Options;
                pinned.Show(null, null);
                pinned.SetCategory(OptionsPanel.InterfacePage);
                Assert.That(pinned.TryRowEnabledForTest(OptionsPanel.InterfacePage, "Minimap: fog of war", out _, out bool greyPinned), Is.True);
                Assert.That(greyPinned, Is.True);
                Assert.That(pinned.TryRowTextForTest(OptionsPanel.InterfacePage, "Minimap: fog of war", out string pinnedText), Is.True);
                Assert.That(pinnedText, Does.Contain("Off"));
                Assert.That(pinned.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Minimap: fog of war", 1), Is.True);
                Assert.That(UserSettings.Current.Minimap.FogOfWar, Is.True, "CLI-pinned row must not mutate saved preference");
            }
            finally
            {
                OptionsPanel.MapFogArgForTest = null;
                UserSettings.Current.Minimap.FogOfWar = savedBefore;
                pinnedView?.Dispose();
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        // ---- Lane B501 (map-fog-walls): the fog volume's side walls ----

        private static void RevealCell(byte[] bitmap, int cx, int cz)
        {
            int bit = cz * MapFog.GridSize + cx;
            bitmap[bit >> 3] |= (byte)(1 << (bit & 7));
        }

        private static bool SamePoint(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 1e-4f;

        private static int CountWallsOnEdge(List<MapFog.FogWall> walls, float x1, float z1, float x2, float z2)
        {
            // One cell edge: a wall counts when its bottom endpoints are this edge's two corners (either order).
            // Matching whole corners, not a line, is what keeps the perpendicular edge's wall out (a line through
            // the edge's corner would count both).
            int n = 0;
            foreach (var w in walls)
            {
                bool ab = SamePoint(w.BottomA, new Vector3(x1, w.BottomA.y, z1)) && SamePoint(w.BottomB, new Vector3(x2, w.BottomB.y, z2));
                bool ba = SamePoint(w.BottomA, new Vector3(x2, w.BottomA.y, z2)) && SamePoint(w.BottomB, new Vector3(x1, w.BottomB.y, z1));
                if (ab || ba) n++;
            }
            return n;
        }

        [Test]
        public void VolumeWallsSingleRevealedCellGetsFourWallsDownToRoomBottom()
        {
            var bmp = new byte[MapFog.BitmapBytes];
            RevealCell(bmp, 3, 5);
            var walls = new List<MapFog.FogWall>();
            int n = MapFog.BuildVolumeWalls(bmp, 0f, 0f, 40f, -332f, 39.2f, walls);
            Assert.That(n, Is.EqualTo(4));
            // the cell spans x 120..160, z -240..-200; each of its four edges gets one wall
            Assert.That(CountWallsOnEdge(walls, 120f, -240f, 120f, -200f), Is.EqualTo(1), "west edge");
            Assert.That(CountWallsOnEdge(walls, 160f, -240f, 160f, -200f), Is.EqualTo(1), "east edge");
            Assert.That(CountWallsOnEdge(walls, 120f, -240f, 160f, -240f), Is.EqualTo(1), "south edge");
            Assert.That(CountWallsOnEdge(walls, 120f, -200f, 160f, -200f), Is.EqualTo(1), "north edge");
            // walls reach the room's bottom and its top
            foreach (var w in walls)
            {
                Assert.That(w.BottomA.y, Is.EqualTo(-332f).Within(1e-3f), "bottom vertex y");
                Assert.That(w.TopA.y, Is.EqualTo(39.2f).Within(1e-3f), "top vertex y");
            }
        }

        [Test]
        public void VolumeWallsAdjacentRevealedCellsShareNoWallBetweenThem()
        {
            var bmp = new byte[MapFog.BitmapBytes];
            RevealCell(bmp, 3, 5);
            RevealCell(bmp, 4, 5);
            var walls = new List<MapFog.FogWall>();
            int n = MapFog.BuildVolumeWalls(bmp, 0f, 0f, 40f, -40f, 0f, walls);
            // 2 cells x 4 edges - 1 shared edge = 6
            Assert.That(n, Is.EqualTo(6));
            Assert.That(CountWallsOnEdge(walls, 160f, -240f, 160f, -200f), Is.EqualTo(0), "shared inside edge must have no wall");
            Assert.That(CountWallsOnEdge(walls, 120f, -240f, 120f, -200f), Is.EqualTo(1));
            Assert.That(CountWallsOnEdge(walls, 200f, -240f, 200f, -200f), Is.EqualTo(1));
        }

        [Test]
        public void VolumeWallsAllUnrevealedAndAllRevealedOnlyPerimeter()
        {
            var none = new byte[MapFog.BitmapBytes];
            var walls = new List<MapFog.FogWall>();
            Assert.That(MapFog.BuildVolumeWalls(none, 0f, 0f, 40f, -40f, 0f, walls), Is.EqualTo(0),
                "nothing revealed -> nothing to wall off; the top quad covers the room");

            var all = new byte[MapFog.BitmapBytes];
            for (int i = 0; i < MapFog.BitmapBytes; i++) all[i] = 0xff;
            int n = MapFog.BuildVolumeWalls(all, 0f, 0f, 40f, -40f, 0f, walls);
            Assert.That(n, Is.EqualTo(64 * 4), "the grid border counts as unrevealed outside");
        }

        [Test]
        public void VolumeWallsCornerCellNormalsPointFromUnrevealedTowardRevealed()
        {
            var bmp = new byte[MapFog.BitmapBytes];
            RevealCell(bmp, 0, 0);
            var walls = new List<MapFog.FogWall>();
            MapFog.BuildVolumeWalls(bmp, 0f, 0f, 40f, -40f, 0f, walls);
            Assert.That(walls.Count, Is.EqualTo(4));
            var normals = new List<Vector3>();
            foreach (var w in walls) normals.Add(w.Normal);
            Assert.That(normals, Has.Exactly(1).EqualTo(new Vector3(1, 0, 0)), "east neighbour revealed -> east normal");
            Assert.That(normals, Has.Exactly(1).EqualTo(new Vector3(0, 0, 1)), "north neighbour revealed -> north normal");
            Assert.That(normals, Has.Exactly(1).EqualTo(new Vector3(-1, 0, 0)), "west grid border unrevealed -> west normal");
            Assert.That(normals, Has.Exactly(1).EqualTo(new Vector3(0, 0, -1)), "south grid border unrevealed -> south normal");
        }

        [Test]
        public void VolumeWallsGuardsAndVolumeRange()
        {
            var bmp = new byte[MapFog.BitmapBytes];
            RevealCell(bmp, 1, 1);
            var walls = new List<MapFog.FogWall>();
            Assert.That(MapFog.BuildVolumeWalls(null, 0f, 0f, 40f, -40f, 0f, walls), Is.EqualTo(0));
            Assert.That(MapFog.BuildVolumeWalls(bmp, 0f, 0f, 0f, -40f, 0f, walls), Is.EqualTo(0), "zero cell size");
            Assert.That(MapFog.BuildVolumeWalls(bmp, 0f, 0f, 40f, 0f, 0f, walls), Is.EqualTo(0), "empty height range");

            var walk = new Bounds(new Vector3(10f, -20f, -30f), new Vector3(100f, 90f, 110f));
            var shell = new Bounds(new Vector3(5f, 0f, -5f), new Vector3(200f, 30f, 220f));
            Assert.That(MapFog.VolumeRange(walk, shell, out float bottom, out float top), Is.True);
            Assert.That(bottom, Is.EqualTo(-65f).Within(1e-3f));
            Assert.That(top, Is.EqualTo(25f).Within(1e-3f));

            Assert.That(MapFog.VolumeRange(null, shell, out bottom, out top), Is.True);
            Assert.That(bottom, Is.EqualTo(-15f).Within(1e-3f));
            Assert.That(top, Is.EqualTo(15f).Within(1e-3f));

            Assert.That(MapFog.VolumeRange(null, null, out _, out _), Is.False, "no bounds at all");
        }

        [Test]
        public void FarClassWaterDrawsButDoesNotStretchShellOrFogRange()
        {
            // Lane B501: a far-class (DobjKind == 1) renderer that still maps a water material must keep drawing
            // into the room's room pass, but neither stretch RoomShell nor the fog volume's height range —
            // both follow the walk bounds and the non-far-class shell only. That is safe: an unrevealed
            // fragment past the volume self-discards (fogVis < .01), so far-class geometry hides without the
            // volume reaching it; the volume's vertical extent only governs where fog draws over revealed area.
            var waterShader = Shader.Find("FFXU/Classic/Water") ?? throw new InvalidOperationException("FFXU/Classic/Water shader missing");
            var seaMat = new Material(waterShader);
            var seaGo = new GameObject("map-fog far sea");
            var seaMesh = new Mesh();
            seaMesh.SetVertices(new[] { new Vector3(-8000f, 5000f, -8000f), new Vector3(8000f, 5000f, 0f), new Vector3(0f, 5000f, 8000f) });
            seaMesh.SetIndices(new[] { 0, 1, 2 }, MeshTopology.Triangles, 0);
            seaMesh.RecalculateBounds();
            try
            {
                Assert.That(MapSurfaces.IsWater(seaMat), Is.True);
                seaGo.AddComponent<MeshFilter>().sharedMesh = seaMesh;
                var seaRenderer = seaGo.AddComponent<MeshRenderer>();
                seaRenderer.sharedMaterial = seaMat;

                using var renderer = new MapRenderer();
                renderer.SetRoom(new Renderer[] { seaRenderer }, new long?[] { 1 });
                Assert.That(renderer.RoomParts, Is.EqualTo(1), "far-class water still maps a material and draws");
                Assert.That(renderer.RoomShell is not { } shell || shell.size.x < 100f,
                    "far-class bounds must not stretch RoomShell (it may be absent with only far-class parts)");

                var before = new byte[MapFog.BitmapBytes];
                RevealDiamond(before, 10, 10);
                renderer.SetFog(true, false, -500f, 500f, 40f, before, true, now: 10.0);
                var range = renderer.FogRangeForChecks;
                Assert.That(range.Top, Is.LessThan(100f),
                    "the fog range follows walk/shell only; the far-class part hides by self-discard, not volume reach");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(seaGo);
                UnityEngine.Object.DestroyImmediate(seaMesh);
                UnityEngine.Object.DestroyImmediate(seaMat);
            }
        }

        [Test]
        public void FogCensusLeaksOnlyUnrevealedGeometryThePlayerCanSee()
        {
            // Lane B501 (sins04, 2 px at remastered pitch 88): the strict census counted a pixel as a leak when
            // neither the mist nor nearer revealed geometry covered it — but the normal render showed nothing at
            // all there (the unrevealed fragment self-discards at fogVis < .01, and the mist's grown footprint
            // ends ~9 units short). The map's dark background showing is not unrevealed geometry: the census may
            // only leak when the unrevealed fragment itself still drew at its own depth (faded but uncovered).
            float tol(float d) => Mathf.Max(.5f, d * .003f);
            float d0 = 2704f;
            Assert.That(MapSelfTest.CensusLeaks(0.51f, d0 + .4f, d0), Is.True, "the unrevealed fragment drew at over half strength at its own depth, uncovered: a leak");
            Assert.That(MapSelfTest.CensusLeaks(0.6f, d0 + 1f, d0), Is.True, "unrevealed geometry at over half strength at its own depth, no mist: a leak");
            Assert.That(MapSelfTest.CensusLeaks(-1f, d0 - 200f, d0), Is.False, "the mist volume is nearest: hidden");
            Assert.That(MapSelfTest.CensusLeaks(0.3f, d0 - tol(d0) - 1f, d0), Is.False, "revealed geometry is nearer: hidden");
            Assert.That(MapSelfTest.CensusLeaks(0f, 99999f, d0), Is.False, "nothing drew (the map's background shows): not a leak");
        }

        [Test]
        public void FogCensusRevealEdgeBlendIsNotALeak()
        {
            // Lane B501 (sins04, the same 2 px at remastered pitch 88, fogA 0.471/0.487): the strict census
            // counted a pixel as a leak when the unrevealed fragment drew at its own depth — but the drawn
            // alpha was below half strength. The census marks a fragment magenta when fogVis < .5, and the
            // normal look legitimately draws exactly that fragment at fogVis (0.01..0.5) — the reveal's soft
            // edge, the same blend every fogged room shows at its boundary. The aux alpha IS the pixel's
            // surface visibility ((1-fade) * fogVis, the colour is lerp(fogBack, col, fogVis) faded by the
            // same fade), so a drawn alpha below .5 is the census's own magenta band, not hidden geometry.
            float d0 = 2704f;
            Assert.That(MapSelfTest.CensusLeaks(0.471f, d0, d0), Is.False, "the reveal's soft edge drew at 47% strength: the census's own magenta band, not a leak");
            Assert.That(MapSelfTest.CensusLeaks(0.487f, d0, d0), Is.False, "the reveal's soft edge drew at 49% strength: the census's own magenta band, not a leak");
        }

        [Test]
        public void FogCensusRevealedFragmentsMustShowAtHalfStrength()
        {
            // Lane B501 round 2 (omeg00/omeg01, all tall-shell rooms): the leak-only census could not see that
            // the fog volume's wall faces had painted OVER the revealed corridor — leaks stayed 0 while the
            // corridor vanished. The opposite direction: a baseline fragment that is revealed (non-magenta,
            // finite aux depth) must not be covered by the FOG at more than half strength. The aux w is the
            // winning fragment's presence: the map surface writes its own visibility (≥ 0), the fog volume
            // writes NEGATIVE mist strength (top -(1-fogVis)·.85, walls -1). Hidden ⇔ w < -.5 — so nearer
            // room geometry over the corridor (a trench wall at an oblique pose, w ≥ 0) is legitimate depth,
            // and the reveal's thin mist (≤ half strength) is the old veil's soft edge, not a burial. The
            // first encoding (fog w = -1 unconditionally) failed this census itself: the top's sub-half-strength
            // mist over revealed ground read as a burial on ~15-24k pixels per pose.
            Assert.That(MapSelfTest.CensusShows(1f), Is.True, "the revealed fragment itself won: shown");
            Assert.That(MapSelfTest.CensusShows(.5f), Is.True, "the map surface's half visibility: shown");
            Assert.That(MapSelfTest.CensusShows(0f), Is.True, "nearer room geometry over the corridor is depth, not fog");
            Assert.That(MapSelfTest.CensusShows(-.5f), Is.True, "mist at exactly half strength: the soft edge, shown");
            Assert.That(MapSelfTest.CensusShows(-.51f), Is.False, "mist beyond half strength covers the corridor");
            Assert.That(MapSelfTest.CensusShows(-1f), Is.False, "an opaque fog wall is nearest: the corridor is buried");
        }

        [Test]
        public void FogCensusBurialNeedsRevealedGroundUnderThePixel()
        {
            // Lane B501 round 2 (omeg00/omeg01 masks + frame, per the lead's picture-over-count rule): after
            // the strength encoding, rem@24 still counted 100% of revealed pixels hidden while the FRAME
            // showed the corridor drawn with cloudy fog — the counted pixels were revealed trench-wall faces
            // that a fog wall legitimately stands in front of (the wall's own ground xz is unrevealed). The
            // census now unprojects each hidden pixel to its own ground and only counts a burial when that
            // ground is revealed; CensusBuried is the verdict per pixel.
            Assert.That(MapSelfTest.CensusBuried(-1f, 1f), Is.True, "an opaque fog wall over revealed ground: the corridor is buried");
            Assert.That(MapSelfTest.CensusBuried(-.9f, .51f), Is.True, "fog beyond half strength over revealed ground: buried");
            Assert.That(MapSelfTest.CensusBuried(-1f, .5f), Is.False, "fog over ground at exactly half reveal: the fog's own edge, legitimate");
            Assert.That(MapSelfTest.CensusBuried(-1f, 0f), Is.False, "a fog wall over unrevealed ground hiding the geometry behind it: the fog doing its job");
            Assert.That(MapSelfTest.CensusBuried(-.3f, 1f), Is.False, "thin mist over revealed ground: the reveal's own soft edge, shown");
            Assert.That(MapSelfTest.CensusBuried(0f, 1f), Is.False, "nearer room geometry over revealed ground: depth, not fog");
        }

        [Test]
        public void RendererBuildsVolumeWallsWithRoomRangeDefaultsWhenNoBounds()
        {
            // Lane B539: B501's box volume is off by default; switched on (for before/after pictures) it still builds
            var bmp = new byte[MapFog.BitmapBytes];
            RevealCell(bmp, 3, 5);
            bool was = MapRenderer.DrawFogVolume;
            MapRenderer.DrawFogVolume = true;
            try
            {
                using var renderer = new MapRenderer();
                Assert.That(renderer.SetFog(true, false, 0f, 0f, 40f, bmp, true), Is.True);
                Assert.That(renderer.FogVolumeWalls, Is.EqualTo(4), "one revealed cell -> 4 walls");
                Assert.That(renderer.FogVolumeBottomY, Is.EqualTo(-40f).Within(1e-3f), "no walk/shell yet -> default bottom");
                Assert.That(renderer.FogVolumeTopY, Is.EqualTo(0f).Within(1e-3f), "no walk/shell yet -> default top");

                // revealing the neighbour grows the walls by exactly the two new edge walls
                var more = (byte[])bmp;
                RevealCell(more, 4, 5);
                Assert.That(renderer.SetFog(true, false, 0f, 0f, 40f, more, true), Is.True);
                Assert.That(renderer.FogVolumeWalls, Is.EqualTo(6));
            }
            finally { MapRenderer.DrawFogVolume = was; }
        }

        [Test]
        public void FogVolumeIsOffAndNotBuiltByDefault()
        {
            // Lane B539 (owner, build 243 omeg00: "only looks okay from the top"): the box volume is gone from normal
            // play. Off, SetFog builds no walls and a repeat call with the same bitmap is a no-op (no stale walls
            // keep invalidating the room every poll).
            Assert.That(MapRenderer.DrawFogVolume, Is.False, "the box volume is off in normal play");
            var bmp = new byte[MapFog.BitmapBytes];
            RevealCell(bmp, 3, 5);
            using var renderer = new MapRenderer();
            Assert.That(renderer.SetFog(true, false, 0f, 0f, 40f, bmp, true, now: 1.0), Is.True);
            Assert.That(renderer.FogVolumeWalls, Is.EqualTo(0), "no walls while the volume is off");
            Assert.That(renderer.SetFog(true, false, 0f, 0f, 40f, bmp, false, now: 1.0), Is.False,
                "an unchanged bitmap is a no-op with the volume off");
        }

        [Test]
        public void ShapePresenceKeepsUnexploredShapeFaintAndBelowHalf()
        {
            // Lane B539: unexplored geometry keeps its silhouette (ink presence > 0) but under half strength until
            // the reveal's half-way point, so the census can tell a fogged shape from shown detail
            Assert.That(MapFog.ShapePresence(0f), Is.EqualTo(.30f).Within(1e-5f));
            Assert.That(MapFog.ShapePresence(1f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(MapFog.ShapePresence(MapFog.WallClearVisibility), Is.LessThan(.5f));
            Assert.That(MapFog.ShapePresence(-1f), Is.EqualTo(.30f).Within(1e-5f), "clamped");
            for (float v = 0f; v < .5f; v += .05f)
            {
                Assert.That(MapFog.ShapePresence(v), Is.GreaterThan(.29f).And.LessThan(.5f), $"fogVis {v}");
                // the census never counts an unexplored surface as a leak, with or without mist
                Assert.That(MapSelfTest.CensusLeaks(MapFog.SurfacePresence(0f, v, 0f), 100f, 100f), Is.False, $"leak at fogVis {v}");
                Assert.That(MapSelfTest.CensusShapeKept(MapFog.SurfacePresence(0f, v, 0f), 100f, 100f), Is.True, $"shape at fogVis {v}");
                Assert.That(MapSelfTest.CensusShapeKept(MapFog.SurfacePresence(0f, v, 1f), 100f, 100f), Is.True, $"shape under full mist at fogVis {v}");
            }
            for (float v = 0f; v < 1f; v += .1f)
                Assert.That(MapFog.ShapePresence(v + .1f), Is.GreaterThanOrEqualTo(MapFog.ShapePresence(v)), "monotonic");
        }

        [Test]
        public void CensusShapeKeptNeedsTheFragmentItselfAtAFaintStrength()
        {
            // Lane B539: the census's third direction. B501's slab passed the leak test because something nearer
            // (the volume) covered every unexplored pixel; the room's shape was gone. Shape kept = the census
            // fragment itself drew at its own depth with faint ink (0 < w < .5).
            float d0 = 2704f;
            Assert.That(MapSelfTest.CensusShapeKept(.30f, d0, d0), Is.True, "faint relief at its own depth");
            Assert.That(MapSelfTest.CensusShapeKept(.135f, d0 + 1f, d0), Is.True, "relief under thick mist");
            Assert.That(MapSelfTest.CensusShapeKept(-1f, d0 - 200f, d0), Is.False, "a fog slab in front: shape lost");
            Assert.That(MapSelfTest.CensusShapeKept(.6f, d0, d0), Is.False, "full strength: that is a leak, not a fogged shape");
            Assert.That(MapSelfTest.CensusShapeKept(0f, 99999f, d0), Is.False, "nothing drew");
            Assert.That(MapSelfTest.CensusShapeKept(.3f, d0 - 50f, d0), Is.False, "other geometry in front");
        }

        [Test]
        public void CensusMarkedNeedsTheMagentaFragmentToOwnTheAux()
        {
            // Lane B539 (sins02 Classic@24, one pixel in every run before and after): a faint revealed layer over a
            // census-marked fragment keeps the pixel magenta-ish but writes its own aux (w 1.0). That is revealed
            // geometry at the layer's depth, not unrevealed geometry: never a census pixel, never a leak.
            Assert.That(MapSelfTest.CensusMarked(255, 0, 255, 0f), Is.True, "the magenta fragment itself");
            Assert.That(MapSelfTest.CensusMarked(240, 40, 230, 0f), Is.True, "magenta, lightly blended, still its aux");
            Assert.That(MapSelfTest.CensusMarked(240, 40, 230, 1f), Is.False, "a revealed layer owns the aux");
            Assert.That(MapSelfTest.CensusMarked(30, 60, 70, 0f), Is.False, "not magenta");
        }

        [Test]
        public void GroundMistComesOnlyFromUnexploredGround()
        {
            // Lane B539: the mist is a layer MistHeight deep over the walkable floor. A revealed point seen across
            // revealed ground carries none (nothing is ever drawn over explored space); unexplored surfaces carry at
            // least the floor; a grazing view through unexplored ground gets thicker, never infinite
            Assert.That(MapFog.Mist(0f, 0f, 1f, 1f), Is.EqualTo(0f), "explored, seen across explored ground");
            Assert.That(MapFog.Mist(0f, 0f, .2f, 1f), Is.EqualTo(0f), "explored at a grazing angle");
            Assert.That(MapFog.Mist(0f, 500f, 1f, 0f), Is.EqualTo(MapFog.MistFloor).Within(1e-5f), "tall unexplored wall: the floor");
            float top = MapFog.Mist(1f, 0f, 1f, 0f), low = MapFog.Mist(1f, 0f, .2f, 0f), grazing = MapFog.Mist(1f, 0f, 0f, 0f);
            Assert.That(low, Is.GreaterThan(top), "a low view crosses more mist");
            Assert.That(grazing, Is.LessThanOrEqualTo(1f).And.GreaterThan(low - 1e-5f), "grazing is clamped by MistMinSine");
            Assert.That(MapFog.Mist(1f, MapFog.MistHeight + 1f, 1f, .5f), Is.EqualTo(MapFog.MistFloor * .5f).Within(1e-5f),
                "above the layer only the floor applies");
            Assert.That(MapFog.Mist(.5f, 0f, 1f, 0f), Is.LessThan(top), "half-hidden ray, thinner mist");
            // review: explored ground behind a full unexplored curtain keeps over half its presence (the census's
            // hidden direction), at any angle
            float curtain = MapFog.Mist(1f, 0f, 0f, 1f);
            Assert.That(curtain, Is.LessThanOrEqualTo(MapFog.MistRevealedCap + 1e-5f), "mist over explored ground is capped");
            Assert.That(MapFog.SurfacePresence(0f, 1f, curtain), Is.GreaterThan(.5f * MapFog.SurfacePresence(0f, 1f, 0f)),
                "explored ground under the thickest curtain is never buried");
        }

        [Test]
        public void CensusMistBuriedJudgesTheRevealedFragmentAgainstItsOwnMistFreePresence()
        {
            // Lane B539 review: the hidden direction must be able to fail now that nothing writes a negative w
            Assert.That(MapSelfTest.CensusMistBuried(.40f, 100f, 1f, 100f), Is.True, "mist cut the explored fragment under half");
            Assert.That(MapSelfTest.CensusMistBuried(.60f, 100f, 1f, 100f), Is.False, "over half: shown");
            Assert.That(MapSelfTest.CensusMistBuried(.40f, 60f, 1f, 100f), Is.False, "a nearer fragment won: depth, not mist");
            Assert.That(MapSelfTest.CensusMistBuried(0f, 100f, 0f, 100f), Is.False, "a fully faded fragment has nothing to bury");
            Assert.That(MapSelfTest.CensusMistBuried(.04f, 100f, .1f, 100f), Is.True, "a faint fragment is judged against its own presence");
        }

        [Test]
        public void MapJumpRetriesOnlyTemporaryRefusals()
        {
            Assert.That(MapSelfTest.JumpRefusalIsTemporary(FFXU.Interop.FfxGame.MapJumpChecking), Is.True);
            Assert.That(MapSelfTest.JumpRefusalIsTemporary(FFXU.Interop.FfxGame.MapJumpPaused), Is.True);
            Assert.That(MapSelfTest.JumpRefusalIsTemporary(null), Is.False, "allowed: jump now");
            Assert.That(MapSelfTest.JumpRefusalIsTemporary("unknown map 0x999"), Is.False, "a real refusal fails at once");
            Assert.That(MapSelfTest.JumpRefusalIsTemporary("a screen fade is in progress"), Is.True, "the cost run's refusal");
            // the paused text must match the native refusal word for word
            var rs = File.ReadAllText(RepoFile(Path.Combine("native", "ffx-unity-core", "src", "game.rs")));
            Assert.That(rs, Does.Contain($"\"{FFXU.Interop.FfxGame.MapJumpPaused}\""));
            // every live-gate refusal (check_gate) waits; no target refusal (check_target) does
            var mj = File.ReadAllText(RepoFile(Path.Combine("native", "ffx-unity-core", "src", "map_jump.rs")));
            string Body(string fn)
            {
                int at = mj.IndexOf("pub fn " + fn + "(", System.StringComparison.Ordinal);
                Assert.That(at, Is.GreaterThanOrEqualTo(0), $"map_jump.rs must have {fn}");
                int end = mj.IndexOf("\n}\n", at, System.StringComparison.Ordinal);
                return mj.Substring(at, end - at);
            }
            var gate = System.Text.RegularExpressions.Regex.Matches(Body("check_gate"), @"Err\(""([^""]+)""\)");
            Assert.That(gate.Count, Is.GreaterThanOrEqualTo(8), "check_gate's refusals were not found");
            foreach (System.Text.RegularExpressions.Match m in gate)
                Assert.That(FFXU.Interop.FfxGame.MapJumpLiveRefusals, Does.Contain(m.Groups[1].Value), "a live-gate refusal the map self-test would not wait on");
            Assert.That(FFXU.Interop.FfxGame.MapJumpLiveRefusals.Length, Is.EqualTo(gate.Count), "a listed refusal check_gate no longer makes");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(Body("check_target"), @"""([^""{]+)"))
                Assert.That(MapSelfTest.JumpRefusalIsTemporary(m.Groups[1].Value), Is.False, $"target refusal '{m.Groups[1].Value}' must fail at once");
        }

        [Test]
        public void MistConstantsAreSharedWithTheShader()
        {
            // Lane B539: the C# twins pin the HLSL's numbers, so the census and tests judge the look the GPU draws
            var hlsl = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/MapCommon.hlsl"));
            float Define(string name)
            {
                var m = System.Text.RegularExpressions.Regex.Match(hlsl, @"#define\s+" + name + @"\s+([0-9.]+)");
                Assert.That(m.Success, Is.True, $"MapCommon.hlsl must #define {name}");
                return float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            Assert.That(Define("MAP_FOG_MIST_HEIGHT"), Is.EqualTo(MapFog.MistHeight));
            Assert.That(Define("MAP_FOG_MIST_DENSITY"), Is.EqualTo(MapFog.MistDensity));
            Assert.That(Define("MAP_FOG_MIST_FLOOR"), Is.EqualTo(MapFog.MistFloor));
            Assert.That(Define("MAP_FOG_MIST_REVEALED_CAP"), Is.EqualTo(MapFog.MistRevealedCap));
            string code = System.Text.RegularExpressions.Regex.Replace(
                System.Text.RegularExpressions.Regex.Replace(hlsl, @"//[^\n]*", ""), @"\s+", "");
            Assert.That(code, Does.Contain("floatMapFogShapePresence(floatfogVis){returnlerp(.30,1,fogVis*fogVis);}"));
            Assert.That(code, Does.Contain("max(abs(v.y),.14)"), "the shallowest sine is MistMinSine");
        }

        [Test]
        public void MapSurfacesDrawUnexploredGeometryInsteadOfDiscardingIt()
        {
            // Lane B539: the room keeps its shape from every orbit angle, so the surface and slab shaders no longer
            // discard unexplored fragments; they draw relief under mist with capped ink presence. The walk layer
            // (grid, rim, gate) still shows only on explored ground.
            string Code(string file)
            {
                var src = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/Resources", file));
                src = System.Text.RegularExpressions.Regex.Replace(src, @"//[^\n]*", "");
                return System.Text.RegularExpressions.Regex.Replace(src, @"\s+", "");
            }
            foreach (var file in new[] { "MapSurface.shader", "MapSlab.shader" })
            {
                var code = Code(file);
                Assert.That(code, Does.Not.Contain("if(fogVis<.01"), $"{file} must not discard unexplored fragments");
                Assert.That(code, Does.Contain("MapFogRevealSoft(i.world.xz)"), $"{file} reads the rounded reveal");
                Assert.That(code, Does.Contain("MapFogMist("), $"{file} draws the ground mist");
                Assert.That(code, Does.Contain("MapFogShapePresence(fogVis)"), $"{file} caps unexplored ink presence");
                Assert.That(code, Does.Contain("MapFogFrontier(i.world.xz,reveal)"), $"{file} lights the edge of explored ground");
            }
            // Classic's visibility is a step, so its frontier must come from its own bilinear mask, not from fogVis
            var common = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/MapCommon.hlsl"));
            common = System.Text.RegularExpressions.Regex.Replace(common, @"\s+", "");
            Assert.That(common, Does.Contain("floatMapFogFrontier(float2worldXZ,floatreveal)"));
            Assert.That(common, Does.Contain("if(_MapFogStyle.x<.5){float2uv="), "Classic's frontier reads its own mask");
            var walk = Code("MapWalk.shader");
            Assert.That(walk, Does.Contain("if(fogVis<.01)discard;"), "the walk layer stays on explored ground only");
            Assert.That(walk, Does.Contain("MapFogRevealSoft(i.world.xz)"), "the walk layer's edge matches the surfaces'");
            Assert.That(walk, Does.Contain("MapFogMist(i.world,"), "the walk layer sits under the same mist");
            foreach (var file in new[] { "MapSurface.shader", "MapSlab.shader" })
                Assert.That(Code(file), Does.Contain("MapFogFrontierGround("), $"{file}: the frontier keeps to the ground");
            Assert.That(Code("MapSurface.shader"), Does.Contain("MapFogMist(i.world,field.y,fogVis)*(1-fade)"),
                "faded geometry takes its mist out with it");
        }

        [Test]
        public void VolumeRimWallsOnlyOverUnrevealedBorderCellsOnExtendedSides()
        {
            var bmp = new byte[MapFog.BitmapBytes];
            RevealCell(bmp, 63, 31); // east grid border
            RevealCell(bmp, 31, 63); // south grid border
            var walls = new List<MapFog.FogWall>();
            // the footprint extends past every side of the grid (origin 0,0, cell 40: x 0..2560, z -2560..0)
            int n = MapFog.BuildVolumeRim(bmp, 0f, 0f, 40f, -40f, 2600f, -2600f, 40f, -332f, 39.2f, walls);
            Assert.That(n, Is.EqualTo(63 + 63 + 64 + 64), "one wall per unrevealed border cell per extended side");
            Assert.That(CountWallsOnEdge(walls, -40f, -40f, -40f, 0f), Is.EqualTo(1), "west rim at x0, cell row 0");
            Assert.That(CountWallsOnEdge(walls, -40f, -2520f, -40f, -2560f), Is.EqualTo(1), "west rim at x0, cell row 63");
            Assert.That(CountWallsOnEdge(walls, 2600f, -1280f, 2600f, -1240f), Is.EqualTo(0), "east rim skips the revealed border cell (63, 31)");
            Assert.That(CountWallsOnEdge(walls, 2600f, -1240f, 2600f, -1200f), Is.EqualTo(1), "east rim cell (63, 30)");
            Assert.That(CountWallsOnEdge(walls, 1240f, -2600f, 1280f, -2600f), Is.EqualTo(0), "south rim skips the revealed border cell (31, 63)");
            Assert.That(CountWallsOnEdge(walls, 1200f, -2600f, 1240f, -2600f), Is.EqualTo(1), "south rim cell (30, 63)");
            Assert.That(CountWallsOnEdge(walls, 1200f, 40f, 1240f, 40f), Is.EqualTo(1), "north rim at z1");
            // normals point outward (away from the grid)
            Assert.That(walls.Where(w => SamePoint(w.BottomA, new Vector3(-40f, w.BottomA.y, w.BottomA.z))).Select(w => w.Normal),
                Has.All.EqualTo(new Vector3(-1, 0, 0)));
            Assert.That(walls.Where(w => SamePoint(w.BottomA, new Vector3(2600f, w.BottomA.y, w.BottomA.z))).Select(w => w.Normal),
                Has.All.EqualTo(new Vector3(1, 0, 0)));
            Assert.That(walls.Where(w => SamePoint(w.BottomA, new Vector3(w.BottomA.x, w.BottomA.y, -2600f))).Select(w => w.Normal),
                Has.All.EqualTo(new Vector3(0, 0, -1)));
            Assert.That(walls.Where(w => SamePoint(w.BottomA, new Vector3(w.BottomA.x, w.BottomA.y, 40f))).Select(w => w.Normal),
                Has.All.EqualTo(new Vector3(0, 0, 1)));
            foreach (var w in walls)
            {
                Assert.That(w.BottomA.y, Is.EqualTo(-332f).Within(1e-3f), "rim bottom y");
                Assert.That(w.TopA.y, Is.EqualTo(39.2f).Within(1e-3f), "rim top y");
            }
        }

        [Test]
        public void VolumeRimNoWallsWhenFootprintInsideTheGrid()
        {
            var bmp = new byte[MapFog.BitmapBytes]; // nothing revealed at all
            var walls = new List<MapFog.FogWall>();
            // exactly the grid's own span: nothing extends past it, so no rim walls
            Assert.That(MapFog.BuildVolumeRim(bmp, 0f, 0f, 40f, 0f, 2560f, -2560f, 0f, -40f, 0f, walls), Is.EqualTo(0));
            Assert.That(walls, Is.Empty);
        }

        [Test]
        public void VolumeRimGuards()
        {
            var bmp = new byte[MapFog.BitmapBytes];
            var walls = new List<MapFog.FogWall>();
            Assert.That(MapFog.BuildVolumeRim(null, 0f, 0f, 40f, -40f, 2600f, -2600f, 40f, -40f, 0f, walls), Is.EqualTo(0), "null bitmap");
            Assert.That(MapFog.BuildVolumeRim(new byte[8], 0f, 0f, 40f, -40f, 2600f, -2600f, 40f, -40f, 0f, walls), Is.EqualTo(0), "short bitmap");
            Assert.That(MapFog.BuildVolumeRim(bmp, 0f, 0f, 0f, -40f, 2600f, -2600f, 40f, -40f, 0f, walls), Is.EqualTo(0), "zero cell size");
            Assert.That(MapFog.BuildVolumeRim(bmp, 0f, 0f, 40f, -40f, 2600f, -2600f, 40f, 0f, 0f, walls), Is.EqualTo(0), "empty height range");
        }

        private sealed class FakeMapServices : IModServices, IModMap
        {
            public readonly List<string> Logs = new();
            public ModMapFogState Fog;
            public ModMapFogState ReadMapFog() => Fog;
            public void Log(string modId, string text, bool error) => Logs.Add(text);
            public void Toast(string modId, string text, bool error) { }
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string? RequestSpeed(double speed) => null;
            public string? RequestPause(object owner, bool on) => null;
            public string? RequestQuickSave() => null;
            public string? BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string? ReadMonsterJson(int id) => null;
            public string? RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public string? ReadKernelJson(string table, int id, out string error) { error = ""; return null; }
            public string? ReadMessage(string document, string key, out string error) { error = ""; return null; }
            public ModFireState ReadFireState() => default;
            public FFXU.Runtime.UI.Blitz.BlitzState? ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState? ReadExtraMenusState() => null;
            public string? SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string? bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = ""; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error) { bones = Array.Empty<string>(); sockets = Array.Empty<string>(); kind = ""; error = ""; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error) { frame = default; error = ""; return false; }
        }

        [Test]
        public void LuaApi19ExposesReadOnlyMapFogAndRevealedShare()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-map-fog-api19-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                void WriteMod(string id, int api, string lua)
                {
                    string mdir = Path.Combine(dir, id);
                    Directory.CreateDirectory(mdir);
                    File.WriteAllText(Path.Combine(mdir, "mod.toml"), $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0\"\napi = {api}\n");
                    File.WriteAllText(Path.Combine(mdir, "main.lua"), lua);
                }

                WriteMod("old18", 18, "ffxu.log('old18:' .. tostring(ffxu.map))");
                WriteMod("fog19", 19, @"
local f1 = ffxu.map.fog()
local s1 = ffxu.map.revealed_share()
local ok, err = pcall(function() f1.active = false end)
ffxu.log(string.format('active=%s enabled=%s share=%.2f cells=%d/%d walk=%d/%d s1=%.2f ro=%s',
    tostring(f1.active), tostring(f1.enabled), f1.revealed_share, f1.revealed_cells, f1.total_cells,
    f1.walkable_revealed, f1.walkable_total, s1, tostring(not ok)))
local f2 = ffxu.map.fog()
ffxu.log('cached=' .. tostring(f1 == f2))
");

                var svc = new FakeMapServices
                {
                    Fog = new ModMapFogState(true, true, true, 130, 4096, 80, 200, 0.4f, 7u),
                };
                var host = new ModHost(svc, new ModState());
                host.LoadAll(dir);

                Assert.That(host.Find("old18").Running, Is.True, host.Find("old18").Error);
                Assert.That(host.Find("fog19").Running, Is.True, host.Find("fog19").Error);
                Assert.That(svc.Logs, Has.Some.EqualTo("old18:nil"));
                Assert.That(svc.Logs, Has.Some.EqualTo("active=true enabled=true share=0.40 cells=130/4096 walk=80/200 s1=0.40 ro=true"));
                Assert.That(svc.Logs, Has.Some.EqualTo("cached=true"));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void FogVolumeGroundNdcMatchesTheCensusPixelFormula()
        {
            // Lane B501 round 5: the volume derived its ground-point ndc from TransformWorldToHClip, but the
            // offscreen pass sets the RAW projection as UNITY_MATRIX_VP while the rasterizer places pixels with
            // the GPU projection — y-mirrored on render targets — so every wall sampled its MIRRORED pixel's
            // ground and buried the revealed corridor at oblique poses (top-down hid the bug by symmetry).
            // The shader must read its ndc from SV_POSITION and the shared _MapViewport, exactly the way
            // MapSelfTest computes a census pixel's ndc; this render pins the two together, and it fails
            // (y-mirrored) against the old TransformWorldToHClip ndc on this y-flip platform.
            var shader = Shader.Find("Hidden/FFXU/Map/Fog") ?? throw new InvalidOperationException("Hidden/FFXU/Map/Fog shader missing");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("no graphics device (-nographics editor): the render needs real pixels; the " +
                    "system-level fail-first evidence is the round-5 diag run, whose aux ndc was y-mirrored " +
                    "against the census formula before the SV_POSITION fix");
            const int w = 64, h = 48;
            // a single colour target: -nographics gives this editor a null device that supports 1 render
            // target, so diag mode 2 carries the ndc proof on the colour channels instead of the aux
            var colour = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBFloat) { name = "fogndc-colour" };
            var readback = new Texture2D(w, h, TextureFormat.RGBAFloat, false);
            var mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            mat.SetFloat("_Side", 1f);
            var wall = new Mesh();
            // a tall wall across the view at an oblique pitch, big enough that its rasterization spans dozens of pixels
            wall.SetVertices(new[] { new Vector3(-400f, 0f, -60f), new Vector3(-400f, 400f, -60f), new Vector3(400f, 400f, -60f), new Vector3(400f, 0f, -60f) });
            wall.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) });
            wall.SetNormals(new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward });
            wall.SetIndices(new[] { 0, 1, 2, 0, 2, 3 }, MeshTopology.Triangles, 0);
            var mask = new Texture2D(1, 1, TextureFormat.R8, false);
            mask.SetPixel(0, 0, new Color(0f, 0f, 0f, 1f));
            mask.Apply();
            try
            {
                var view = Matrix4x4.LookAt(new Vector3(0f, 220f, 340f), new Vector3(0f, 60f, -60f), Vector3.up);
                var proj = Matrix4x4.Perspective(45f, (float)w / h, 1f, 4000f);
                // production's exact pair: the fog volume's ground matrix is built from the GPU projection
                var gpuVp = GL.GetGPUProjectionMatrix(proj, true) * view;
                var vp = new Rect(0, 0, w, h);

                var cmd = new CommandBuffer { name = "fog-ground-ndc test" };
                cmd.SetRenderTarget(new RenderTargetIdentifier(colour));
                cmd.ClearRenderTarget(true, true, new Color(0f, 0f, 0f, 0f));
                cmd.SetViewport(vp);
                cmd.SetViewProjectionMatrices(view, proj);
                cmd.SetGlobalVector("_MapViewport", new Vector4(vp.x, vp.y, vp.width, vp.height));
                cmd.SetGlobalMatrix("_MapFogClipToPlane", MapRenderer.PlaneToClip(gpuVp, 0f).inverse);
                cmd.SetGlobalTexture("_MapFogTex", mask);
                cmd.SetGlobalVector("_MapFogRect", new Vector4(-400f, 400f, 1f / 800f, 0f));
                cmd.SetGlobalVector("_MapFogStyle", new Vector4(1f, 0f, 0f, 0f));
                cmd.SetGlobalFloat("_MapFogDiag", 2f); // ndc proof on the colour target (no MRT under -nographics)
                cmd.DrawMesh(wall, Matrix4x4.identity, mat);
                Graphics.ExecuteCommandBuffer(cmd);

                var tmp = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBFloat);
                Graphics.CopyTexture(colour, tmp);
                var prevActive = RenderTexture.active;
                RenderTexture.active = tmp;
                readback.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                readback.Apply();
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(tmp);

                var px = readback.GetPixels();
                int covered = 0;
                for (int y = 8; y < h - 8; y += 4)
                {
                    for (int x = 8; x < w - 8; x += 4)
                    {
                        int i = y * w + x;
                        if (px[i].b <= 0f) continue; // not the wall (B = clip.w): skip
                        covered++;
                        float cnx = 2f * (x + .5f - vp.x) / vp.width - 1f;  // the census self-test's pixel formula
                        float cny = 2f * (y + .5f - vp.y) / vp.height - 1f;
                        Assert.That(px[i].r, Is.EqualTo(cnx).Within(0.02f),
                            $"shader ground ndc.x at pixel ({x},{y}): {px[i].r:F4} vs census {cnx:F4}");
                        Assert.That(px[i].g, Is.EqualTo(cny).Within(0.02f),
                            $"shader ground ndc.y at pixel ({x},{y}): {px[i].g:F4} vs census {cny:F4} (a y-mirror here means the ground lookup is reading the mirrored pixel)");
                    }
                }
                Assert.That(covered, Is.GreaterThanOrEqualTo(12), "the wall quad covered too few census pixels — test setup broken");
            }
            finally
            {
                RenderTexture.active = null;
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(mask);
                UnityEngine.Object.DestroyImmediate(wall);
                UnityEngine.Object.DestroyImmediate(mat);
                colour.Release(); UnityEngine.Object.DestroyImmediate(colour);
            }
        }

        [Test]
        public void FogGroundMathContractHeadless()
        {
            // Lane B501: the headless half of the ndc fix — runs in every gate (unity.sh test is always
            // -nographics), and it is RED against the old shader, which derived its ndc from
            // TransformWorldToHClip: that ndc is y-mirrored against the pixel the rasterizer actually
            // places (raw projection vs GPU projection on render targets), so the wall sampled its
            // mirrored pixel's ground and buried the revealed corridor at oblique poses (round 5).
            // FogVolumeGroundNdcMatchesTheCensusPixelFormula adds the on-GPU render where a graphics
            // device exists; this test pins the same contract without one.

            // 1. FogGroundNdc IS the census pixel formula, viewport-relative (not centred).
            var vp = new Rect(12.5f, 7.25f, 4096f, 3072f);
            for (int y = 0; y < 16; y += 5)
                for (int x = 0; x < 16; x += 5)
                {
                    var n = MapRenderer.FogGroundNdc(x, y, vp);
                    Assert.That(n.x, Is.EqualTo(2f * (x + .5f - vp.x) / vp.width - 1f).Within(1e-5f), $"ndc.x at ({x},{y})");
                    Assert.That(n.y, Is.EqualTo(2f * (y + .5f - vp.y) / vp.height - 1f).Within(1e-5f), $"ndc.y at ({x},{y})");
                }

            // 2. FogGroundPoint mirrors the shader's per-pixel unprojection exactly, so through
            //    PlaneToClip the pair is invertible: ground point -> pixel ndc -> same ground point.
            var proj = Matrix4x4.Perspective(45f, 4f / 3f, 1f, 4000f);
            var view = Matrix4x4.LookAt(new Vector3(0f, 220f, 340f), new Vector3(0f, 60f, -60f), Vector3.up);
            var vpM = proj * view;
            var clipToPlane = MapRenderer.PlaneToClip(vpM, 0f).inverse;
            for (int y = 4; y < 44; y += 8)
                for (int x = 4; x < 60; x += 8)
                {
                    var ndc = MapRenderer.FogGroundNdc(x, y, new Rect(0, 0, 64, 48));
                    var p = MapRenderer.FogGroundPoint(ndc, clipToPlane);
                    var back = vpM * new Vector4(p.x, 0f, p.y, 1f);
                    Assert.That(back.x / back.w, Is.EqualTo(ndc.x).Within(1e-3f), $"ground->pixel round trip ndc.x at ({x},{y})");
                    Assert.That(back.y / back.w, Is.EqualTo(ndc.y).Within(1e-3f), $"ground->pixel round trip ndc.y at ({x},{y})");
                }

            // 3. The y-mirror, the round-5 failure itself, as pure math. The GPU projection that
            //    rasterizes pixels is the raw projection y-flipped on render targets (what
            //    GL.GetGPUProjectionMatrix produces), so a ground fragment the GPU places at pixel
            //    ndc g carries the RAW ndc (g.x, -g.y) — the only ndc a vertex shader ever sees.
            //    The old shader fed that mirrored ndc to the unprojection and sampled a DIFFERENT
            //    ground than the census pixel's, everywhere off the horizon.
            var flip = Matrix4x4.identity;
            flip.m11 = -1f;
            var gpuVp = flip * vpM;
            for (int y = 4; y < 44; y += 8)
                for (int x = 4; x < 60; x += 8)
                {
                    var g = MapRenderer.FogGroundNdc(x, y, new Rect(0, 0, 64, 48));
                    if (Mathf.Abs(g.y) < 0.2f) continue; // the mirror is invisible on the horizon line
                    // what the old shader's TransformWorldToHClip produced at this pixel: the raw
                    // ndc of the ground fragment, mirrored against the pixel's own formula ndc
                    var oldNdc = new Vector2(g.x, -g.y);
                    var s = MapRenderer.FogGroundPoint(oldNdc, clipToPlane);
                    // the raw projection agrees that s sits at the mirrored ndc...
                    var back = vpM * new Vector4(s.x, 0f, s.y, 1f);
                    Assert.That(back.x / back.w, Is.EqualTo(oldNdc.x).Within(1e-3f), $"raw ndc.x of the pixel's fragment at ({x},{y})");
                    Assert.That(back.y / back.w, Is.EqualTo(oldNdc.y).Within(1e-3f), $"raw ndc.y of the pixel's fragment at ({x},{y})");
                    // ...while the GPU projection rasterizes s into exactly this pixel — so the
                    // fragment under the pixel genuinely carries the mirrored raw ndc
                    var placed = gpuVp * new Vector4(s.x, 0f, s.y, 1f);
                    Assert.That(placed.x / placed.w, Is.EqualTo(g.x).Within(1e-3f), $"gpu placement ndc.x at ({x},{y})");
                    Assert.That(placed.y / placed.w, Is.EqualTo(g.y).Within(1e-3f), $"gpu placement ndc.y at ({x},{y})");
                    // yet the census ground for this pixel is unprojected from g, a DIFFERENT point
                    var p = MapRenderer.FogGroundPoint(g, clipToPlane);
                    Assert.That(Mathf.Abs(s.x - p.x) + Mathf.Abs(s.y - p.y), Is.GreaterThan(0.5f),
                        $"the mirrored ndc must select a DIFFERENT ground point at ({x},{y}) (oblique view)");
                }

            // 4. The shader keeps the contract in its source: the ndc comes from SV_POSITION + the shared
            //    viewport, never from a projection-derived varying (the old code wrote o.ndc, noperspective).
            var src = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/Resources/MapFog.shader"));
            Assert.That(src, Does.Contain("i.clip.x - _MapViewport.x"),
                "the fog shader must derive ndc.x from SV_POSITION + _MapViewport (the census formula)");
            Assert.That(src, Does.Contain("i.clip.y - _MapViewport.y"),
                "the fog shader must derive ndc.y from SV_POSITION + _MapViewport (the census formula)");
            Assert.That(src, Does.Not.Contain("noperspective"),
                "the fog shader must not carry a noperspective ndc varying (the round-3 approach: y-mirrored against the rasterized pixel)");
            Assert.That(src, Does.Not.Contain("o.ndc"),
                "the fog shader must not write an ndc varying — projection-derived ndcs are y-mirrored on render targets");
        }

        private static string FogShaderCode()
        {
            // the shader's code without comments or whitespace, so a pin on its formula survives reformatting
            var src = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/Resources/MapFog.shader"));
            src = System.Text.RegularExpressions.Regex.Replace(src, @"//[^\n]*", "");
            return System.Text.RegularExpressions.Regex.Replace(src, @"\s+", "");
        }

        [Test]
        public void FogShaderNdcFormulaIsTheSharedOneWhateverTheLayout()
        {
            // Review (B501): the source pin is only as good as its tolerance. The ndc formula must be the one
            // FogGroundNdc computes — (SV_POSITION - viewport origin) / viewport size * 2 - 1 on both axes — read
            // off the shader with whitespace and comments removed, so a re-indent or a wrapped line keeps it green
            // and only a real change of formula (a projection-derived ndc, a dropped viewport term, a y flip) fails.
            var code = FogShaderCode();
            Assert.That(code, Does.Contain("2*(i.clip.x-_MapViewport.x)/_MapViewport.z-1"),
                "ndc.x must be FogGroundNdc's formula on SV_POSITION");
            Assert.That(code, Does.Contain("2*(i.clip.y-_MapViewport.y)/_MapViewport.w-1"),
                "ndc.y must be FogGroundNdc's formula on SV_POSITION, unflipped (the GPU projection already carries the flip)");
            Assert.That(code, Does.Not.Contain("noperspective"));
            Assert.That(code, Does.Not.Contain("o.ndc"));
        }

        [Test]
        public void FogWallClearThresholdIsOneNamedConstantSharedByShaderAndCensus()
        {
            // Review (B501): a wall fragment is dropped where its ground is at least this visible, and the census
            // judges a burial by the same number. Six rounds tuned it by hand; it is now one named constant on
            // each side (C# MapFog.WallClearVisibility, HLSL MAP_FOG_WALL_CLEAR) and this pins them together.
            Assert.That(MapFog.WallClearVisibility, Is.EqualTo(.5f));
            var hlsl = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/MapCommon.hlsl"));
            var m = System.Text.RegularExpressions.Regex.Match(hlsl, @"#define\s+MAP_FOG_WALL_CLEAR\s+([0-9.]+)");
            Assert.That(m.Success, Is.True, "MapCommon.hlsl must #define MAP_FOG_WALL_CLEAR");
            Assert.That(float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                Is.EqualTo(MapFog.WallClearVisibility), "the shader's wall threshold and the census's must be one number");
            Assert.That(FogShaderCode(), Does.Contain("if(fogVis>MAP_FOG_WALL_CLEAR)discard;"),
                "the wall's discard must use the named threshold");
            Assert.That(MapSelfTest.CensusBuried(-1f, MapFog.WallClearVisibility + .01f), Is.True);
            Assert.That(MapSelfTest.CensusBuried(-1f, MapFog.WallClearVisibility), Is.False);
        }

        [Test]
        public void FogStateRingStaysIdleOutsideTheCensus()
        {
            // Review (B501): the census's mask-state ring hashed the whole 16 KB smooth mask on every room draw
            // and every reveal step in normal play. It records only while the --map-fog-walls self-test runs.
            var bmp = new byte[MapFog.BitmapBytes];
            RevealCell(bmp, 3, 5);
            using var renderer = new MapRenderer();
            int before = MapRenderer.FogStateNextForChecks;
            var historyBefore = MapRenderer.FogStateHistoryForChecks;
            renderer.SetFog(true, false, 0f, 0f, 40f, bmp, true, now: 1.0);
            var more = (byte[])bmp.Clone();
            RevealCell(more, 4, 5);
            renderer.SetFog(true, false, 0f, 0f, 40f, more, true, now: 2.0);
            Assert.That(MapRenderer.FogStateNextForChecks, Is.EqualTo(before), "no ring entry outside the census");
            Assert.That(MapRenderer.FogStateHistoryForChecks, Is.EqualTo(historyBefore));

            renderer.FogCensus = true;
            var third = (byte[])more.Clone();
            RevealCell(third, 5, 5);
            renderer.SetFog(true, false, 0f, 0f, 40f, third, true, now: 3.0);
            Assert.That(MapRenderer.FogStateNextForChecks, Is.EqualTo(before), "the census flag alone does not record");

            MapRenderer.FogStateRecording = true; // what --map-fog-walls sets for its whole run
            try
            {
                var fourth = (byte[])third.Clone();
                RevealCell(fourth, 6, 5);
                renderer.SetFog(true, false, 0f, 0f, 40f, fourth, true, now: 4.0);
                Assert.That(MapRenderer.FogStateNextForChecks, Is.Not.EqualTo(before), "the self-test still records its state");
            }
            finally { MapRenderer.FogStateRecording = false; }
        }
            // ---- Lane B593 (map-fog-strength) ----

        [Test]
        public void VeilConstantsAreSharedWithTheShader()
        {
            var hlsl = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/MapCommon.hlsl"));
            float Define(string name)
            {
                var m = System.Text.RegularExpressions.Regex.Match(hlsl, @"#define\s+" + name + @"\s+([0-9.]+)");
                Assert.That(m.Success, Is.True, $"MapCommon.hlsl must #define {name}");
                return float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            Assert.That(Define("MAP_FOG_VEIL_MAX"), Is.EqualTo(MapFog.VeilMax));
            Assert.That(Define("MAP_FOG_VEIL_INK"), Is.EqualTo(MapFog.VeilInkFloor));
            string code = System.Text.RegularExpressions.Regex.Replace(
                System.Text.RegularExpressions.Regex.Replace(hlsl, @"//[^\n]*", ""), @"\s+", "");
            Assert.That(code, Does.Contain("floatMapFogVeil(floatfogVis){returnsaturate(_MapFogStyle.y)*MAP_FOG_VEIL_MAX*(1-smoothstep(0,.5,fogVis));}"),
                "the veil is the strength times VeilMax, gone by the reveal's half-way point (MapFog.Veil)");
            Assert.That(code, Does.Contain("floatMapFogVeilInk(floatveil){return1-(1-MAP_FOG_VEIL_INK)*veil;}"));
            // the census zone encoding the legibility measure decodes (MapSelfTest.CensusZone)
            Assert.That(code, Does.Contain("returnzone*.2+.1*saturate(fogVis);"));
        }

        [Test]
        public void VeilHidesUnexploredGroundAndNeverExploredGround()
        {
            // full strength: unexplored ground is almost all haze and keeps only a fifth of its ink
            Assert.That(MapFog.Veil(1f, 0f), Is.EqualTo(MapFog.VeilMax).Within(1e-6));
            Assert.That(MapFog.VeilInk(MapFog.Veil(1f, 0f)), Is.LessThan(.25f));
            // explored ground and the frontier band (fogVis >= .5) never carry any veil, at any strength
            foreach (float s in new[] { 0f, .5f, 1f })
                foreach (float v in new[] { .5f, .6f, .9f, 1f })
                    Assert.That(MapFog.Veil(s, v), Is.EqualTo(0f), $"veil on explored ground at strength {s}, fogVis {v}");
            // strength 0 is B539's look exactly
            foreach (float v in new[] { 0f, .2f, .4f })
            {
                Assert.That(MapFog.Veil(0f, v), Is.EqualTo(0f));
                Assert.That(MapFog.SurfacePresence(0f, v, .3f, MapFog.Veil(0f, v)), Is.EqualTo(MapFog.SurfacePresence(0f, v, .3f)));
            }
            // monotonic in strength and falling with visibility
            Assert.That(MapFog.Veil(.5f, 0f), Is.LessThan(MapFog.Veil(1f, 0f)));
            Assert.That(MapFog.Veil(1f, .3f), Is.LessThan(MapFog.Veil(1f, .1f)));
        }

        [Test]
        public void VeiledGroundStillPassesTheLeakAndShapeRules()
        {
            // the veil lowers unexplored ink, but the census still sees a faint shape (B539's other rule) and never a leak
            for (float v = 0f; v < .5f; v += .05f)
            {
                float w = MapFog.SurfacePresence(0f, v, 1f, MapFog.Veil(1f, v));
                Assert.That(MapSelfTest.CensusLeaks(w, 100f, 100f), Is.False, $"leak at fogVis {v}");
                Assert.That(MapSelfTest.CensusShapeKept(w, 100f, 100f), Is.True, $"shape at fogVis {v} (w {w:F3})");
            }
            // explored ground keeps its full presence (the hidden rule)
            Assert.That(MapFog.SurfacePresence(0f, 1f, 0f, MapFog.Veil(1f, 1f)), Is.EqualTo(1f));
        }

        [Test]
        public void FogStrengthSettingDefaultsStrongAndClamps()
        {
            var settings = new MapSettings();
            Assert.That(settings.FogStrength, Is.EqualTo(1f), "the stronger fog is the default");
            settings.FogStrength = 3f; settings.Clamp(); Assert.That(settings.FogStrength, Is.EqualTo(1f));
            settings.FogStrength = -1f; settings.Clamp(); Assert.That(settings.FogStrength, Is.EqualTo(0f));
            settings.FogStrength = float.NaN; settings.Clamp(); Assert.That(settings.FogStrength, Is.EqualTo(MapSettings.DefaultFogStrength));
            Assert.That(MapSettings.ParseFogStrength("0"), Is.EqualTo(0f));
            Assert.That(MapSettings.ParseFogStrength("0.5"), Is.EqualTo(.5f));
            Assert.That(MapSettings.ParseFogStrength("2"), Is.EqualTo(1f));
            Assert.That(MapSettings.ParseFogStrength("strong"), Is.Null);
            Assert.That(MapSettings.ParseFogStrength(null), Is.Null);
            var run = new MapSettings().WithOverrides(a => a == "minimap-fog-strength" ? "0.25" : null);
            Assert.That(run.FogStrength, Is.EqualTo(.25f));
            // an old settings file without the field keeps the strong default
            var old = new MapSettings();
            JsonUtility.FromJsonOverwrite("{\"FogOfWar\":true}", old);
            Assert.That(old.FogStrength, Is.EqualTo(1f));
        }

        [Test]
        public void FogStrengthReachesTheShaderAndRedrawsTheMap()
        {
            var src = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/MapRenderer.cs"));
            src = System.Text.RegularExpressions.Regex.Replace(src, @"\s+", "");
            Assert.That(src, Does.Contain("newVector4(_fogClassicLook?0f:1f,_fogStrength,0f,0f)"), "_MapFogStyle.y carries the strength");
            Assert.That(src, Does.Contain("_fogStrength=v;_fogVersion++;_live.HasBase=_still.HasBase=false;"),
                "a strength change redraws the live and still room pictures");
            foreach (var file in new[] { "MapSurface.shader", "MapSlab.shader" })
            {
                var code = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/Resources", file));
                code = System.Text.RegularExpressions.Regex.Replace(code, @"\s+", "");
                Assert.That(code, Does.Contain("floatveil=MapFogVeil(fogVis);"), $"{file} lays the veil");
                Assert.That(code, Does.Contain("MapFogVeilTone(i.world.xz)"), $"{file}: the veil's tone is the world xz only");
                Assert.That(code, Does.Contain("MapFogVeilInk(veil)"), $"{file} thins unexplored ink under the veil");
            }
        }

        [Test]
        public void FogStrengthHasNoSettingRow()
        {
            // lane B593: only the full veil passed the legibility census (Light, .5, left a 18-29 level silhouette in
            // all four fog rooms), so there is one look and no Options row; the field stays for hand edits + overrides
            var src = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/OptionsPanel.cs"));
            Assert.That(src, Does.Not.Contain("fog strength"));
        }

        [Test]
        public void CensusZoneDecodesWhatTheShaderWrites()
        {
            // the census pass's aux w: zone * .2 + .1 * fogVis, fogVis < .5 there
            for (int zone = 0; zone <= 2; zone++)
                foreach (float v in new[] { 0f, .04f, .2f, .49f })
                {
                    float w = zone * .2f + .1f * v;
                    Assert.That(MapSelfTest.CensusZone(w), Is.EqualTo(zone), $"zone {zone} fogVis {v}");
                    Assert.That(MapSelfTest.CensusZoneVisibility(w), Is.EqualTo(v).Within(1e-4f));
                    Assert.That(MapSelfTest.CensusMarked(255, 0, 255, w), Is.True, "every zone stays census-marked (w < .5)");
                }
        }

        static (Color32[] census, Color[] cAux, Color[] nAux, Color32[] pic) LegibilityScene(int w, int h, Func<int, int, byte> floorLuma, Func<int, int, byte> offLuma, byte backLuma = 20)
        {
            // left half: unexplored (top rows a floor corridor, the rest beside it); right half: explored room;
            // the last 10 columns: empty backdrop (nothing drawn in either pass, the depth clear)
            int n = w * h;
            var census = new Color32[n]; var cAux = new Color[n]; var nAux = new Color[n]; var pic = new Color32[n];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    bool unexplored = x < w / 2, floor = y < h / 2;
                    if (x >= w - 10)
                    {
                        census[i] = new Color32(8, 20, 26, 255);
                        cAux[i] = new Color(0, 0, 60000f, 0f);
                        nAux[i] = new Color(0, 0, 60000f, 0f);
                        pic[i] = new Color32(backLuma, backLuma, backLuma, 255);
                    }
                    else if (unexplored)
                    {
                        census[i] = new Color32(255, 0, 255, 255);
                        cAux[i] = new Color(0, 0, 100f, floor ? 0f : .2f);
                        nAux[i] = new Color(0, 0, 100f, .1f);
                        byte l = floor ? floorLuma(x, y) : offLuma(x, y);
                        pic[i] = new Color32(l, l, l, 255);
                    }
                    else
                    {
                        census[i] = new Color32(40, 90, 90, 255);
                        cAux[i] = new Color(0, 0, 100f, 1f);
                        nAux[i] = new Color(0, 0, 100f, 1f);
                        byte l = (byte)(((x / 3 + y / 3) & 1) == 0 ? 60 : 140); // a textured explored room
                        pic[i] = new Color32(l, l, l, 255);
                    }
                }
            return (census, cAux, nAux, pic);
        }

        [Test]
        public void LegibilityFailsAPaleCorridorAndReliefButPassesAHaze()
        {
            const int W = 80, H = 60;
            // B539's look: a pale mist band on the floor, lit relief with edges beside it
            var (c1, a1, n1, p1) = LegibilityScene(W, H, (x, y) => 120, (x, y) => (byte)((x / 4 & 1) == 0 ? 40 : 80));
            var before = MapSelfTest.CensusLegibility(c1, a1, n1, p1, W, H);
            Assert.That(before.GapJudged && before.EdgeJudged, Is.True);
            Assert.That(MapSelfTest.LegibilityPasses(before, out var why1), Is.False, before.ToString());
            Assert.That(why1, Is.Not.Empty);
            // the veil: one gentle haze just over the backdrop, floor and beside alike
            var (c2, a2, n2, p2) = LegibilityScene(W, H, (x, y) => (byte)(24 + x / 20), (x, y) => (byte)(24 + x / 20));
            var after = MapSelfTest.CensusLegibility(c2, a2, n2, p2, W, H);
            Assert.That(MapSelfTest.LegibilityPasses(after, out var why2), Is.True, why2 + " " + after);
            Assert.That(after.Gap, Is.LessThan(1f));
            Assert.That(after.EdgeRatio, Is.LessThan(.05f));
            Assert.That(after.SilhouetteJudged, Is.True);
        }

        [Test]
        public void LegibilityFailsAPaleEvenHazeAgainstTheDarkBackdrop()
        {
            // the first B593 round: an even haze (no gap, no edges) but 35 levels over the backdrop, so the room's
            // outline drew every corridor; the veil that sinks to a few levels over the backdrop passes
            const int W = 80, H = 60;
            var (c1, a1, n1, p1) = LegibilityScene(W, H, (x, y) => 55, (x, y) => 55, backLuma: 20);
            var pale = MapSelfTest.CensusLegibility(c1, a1, n1, p1, W, H);
            Assert.That(pale.Gap, Is.LessThan(MapSelfTest.LegibilityGapMax));
            Assert.That(pale.SilhouetteJudged, Is.True);
            Assert.That(pale.Silhouette, Is.EqualTo(35f).Within(.5f));
            Assert.That(MapSelfTest.LegibilityPasses(pale, out var why), Is.False, pale.ToString());
            Assert.That(why, Does.Contain("silhouette"));
            var (c2, a2, n2, p2) = LegibilityScene(W, H, (x, y) => (byte)(24 + x / 20), (x, y) => (byte)(24 + x / 20), backLuma: 20);
            var sunk = MapSelfTest.CensusLegibility(c2, a2, n2, p2, W, H);
            Assert.That(MapSelfTest.LegibilityPasses(sunk, out var why2), Is.True, why2 + " " + sunk);
        }

        [Test]
        public void VeilToneSitsJustAboveTheMapBackdrop()
        {
            // the veil's tone range (MapFogVeilTone) stays within a few levels of MapRenderer.BackColour, so the
            // unexplored room's silhouette is lost in the dark (LegibilitySilhouetteMax)
            var hlsl = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Map/MapCommon.hlsl"));
            var m = System.Text.RegularExpressions.Regex.Match(hlsl,
                @"float3 MapFogVeilTone\(float2 xz\)\s*\{[^}]*lerp\(float3\(([^)]*)\),\s*float3\(([^)]*)\)");
            Assert.That(m.Success, Is.True, "MapFogVeilTone lerps between two float3 tones");
            float Luma(string rgb)
            {
                var v = rgb.Split(',');
                float F(int k) => float.Parse(v[k].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                return (.299f * F(0) + .587f * F(1) + .114f * F(2)) * 255f;
            }
            var back = MapRenderer.BackColour;
            float backLuma = (.299f * back.r + .587f * back.g + .114f * back.b) * 255f;
            foreach (var g in new[] { m.Groups[1].Value, m.Groups[2].Value })
            {
                float d = Luma(g) - backLuma;
                Assert.That(d, Is.GreaterThan(0f), $"veil tone {g} is above the backdrop (something is there)");
                Assert.That(d, Is.LessThan(MapSelfTest.LegibilitySilhouetteMax), $"veil tone {g} stays near the backdrop");
            }
        }

        [Test]
        public void LegibilitySkipsTheRevealFeatherAndNearerGeometry()
        {
            const int W = 80, H = 60;
            var (c, a, n, p) = LegibilityScene(W, H, (x, y) => 200, (x, y) => 40);
            // every unexplored pixel either in the reveal's feather or behind nearer geometry: nothing is judged
            for (int i = 0; i < c.Length; i++)
            {
                if (c[i].r != 255) continue;
                if ((i & 1) == 0) a[i].a += .03f; // fogVis .3 in the census encoding: the feather
                else n[i].b = 50f;                // something nearer won the normal render
            }
            var l = MapSelfTest.CensusLegibility(c, a, n, p, W, H);
            Assert.That(l.Deep, Is.EqualTo(0));
            Assert.That(l.GapJudged, Is.False);
            Assert.That(MapSelfTest.LegibilityPasses(l, out _), Is.True);
        }
    }
}
