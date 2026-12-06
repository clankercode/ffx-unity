using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B129 (ui-hitches): rule tests for deferred GPU read-backs, off-action target allocation, non-blocking restore, and map material refresh.</summary>
    public sealed class UiHitchesTests
    {
        private static string RuntimeFile(string relative) =>
            Path.Combine(Application.dataPath, "FFXU", "Runtime", relative);

        [Test]
        public void DeferredGpuReadbackWaitsUntilAfterTheDrawFrame()
        {
            Assert.That(BugReports.ReadyForReadback(10, 10), Is.False, "never request read-back on the frame the target was drawn");
            Assert.That(BugReports.ReadyForReadback(10, 9), Is.False);
            Assert.That(BugReports.ReadyForReadback(10, 11), Is.True, "frame +1 is ready for read-back");
            Assert.That(BugReports.ReadyForReadback(10, 15), Is.True);
        }

        [Test]
        public void BugReportMapPictureDoesNotRequestReadbackInTheSameMethodAsDrawStill()
        {
            string source = File.ReadAllText(RuntimeFile(Path.Combine("Debug", "BugReports.cs")));
            int start = source.IndexOf("private Task<byte[]?>? MapPicture()", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0), "MapPicture method should exist");
            int next = source.IndexOf("private void ReadMap()", start, StringComparison.Ordinal);
            Assert.That(next, Is.GreaterThan(start), "ReadMap method should follow MapPicture");
            string mapPictureBody = source.Substring(start, next - start);
            Assert.That(mapPictureBody, Does.Contain("DrawStill("));
            Assert.That(mapPictureBody, Does.Not.Contain("AsyncGPUReadback.Request"),
                "MapPicture must defer AsyncGPUReadback.Request to a later frame (ReadMap)");
        }

        [Test]
        public void FoliageProbeDefersAsyncReadbackToNextFramePhase()
        {
            string source = File.ReadAllText(RuntimeFile(Path.Combine("Look", "Foliage", "FoliageRuntime.cs")));
            Assert.That(source, Does.Contain("SubmitTextureReadback"), "FoliageRuntime must have a deferred SubmitTextureReadback phase");
            int probeCase = source.IndexOf("case SetupPhase.ProbeTextures:", StringComparison.Ordinal);
            int submitCase = source.IndexOf("case SetupPhase.SubmitTextureReadback:", StringComparison.Ordinal);
            Assert.That(probeCase, Is.GreaterThan(0));
            Assert.That(submitCase, Is.GreaterThan(probeCase));
            string probeBody = source.Substring(probeCase, submitCase - probeCase);
            Assert.That(probeBody, Does.Contain("setup.Phase = SetupPhase.SubmitTextureReadback"),
                "ProbeTextures must yield a frame before requesting AsyncGPUReadback");
        }

        [Test]
        public void FilmStripClassifierDistinguishesFilmAndSurfaceTilesInOneStrip()
        {
            const int size = 4;
            const int stripW = size * 2;
            var pixels = new NativeArray<Color32>(stripW * size, Allocator.Temp);
            try
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        // Tile 0: flat dark shadow film (light ~0.08, range 0)
                        pixels[y * stripW + x] = new Color32(20, 20, 20, 255);
                        // Tile 1: varied textured surface (wide colour spread)
                        byte v = (byte)((x + y) % 2 == 0 ? 40 : 210);
                        pixels[y * stripW + size + x] = new Color32(v, (byte)(255 - v), 120, 255);
                    }
                }
                Assert.That(MapRenderer.ClassifyFilmTile(pixels, stripW, 0, size), Is.True, "flat dark tile is a film");
                Assert.That(MapRenderer.ClassifyFilmTile(pixels, stripW, size, size), Is.False, "varied tile is a surface");
            }
            finally
            {
                pixels.Dispose();
            }
        }
    }
}
