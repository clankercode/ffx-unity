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

        // The checkout's root is the first folder above the project that holds the file: tools/unity.sh and
        // tools/release.sh run the tests in a mirror under .scratch/, so a fixed "../../.." from Assets lands there.
        private static string RepoFile(string relative)
        {
            for (var dir = new DirectoryInfo(Application.dataPath); dir != null; dir = dir.Parent)
            {
                string path = Path.Combine(dir.FullName, relative);
                if (File.Exists(path)) return path;
            }
            throw new FileNotFoundException($"{relative} not found above {Application.dataPath}");
        }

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
            int start = source.IndexOf("private Task<KeptPng?>? MapPicture()", StringComparison.Ordinal);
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

        [Test]
        public void MapRendererSameStillBaseMatchesIdenticalPoseAndRejectsChanges()
        {
            var pose = new MapPose(new Vector3(10, 2, -5), 45f, 52f, 120f, 30f);
            var frame = new MapFrame { Pose = pose, Width = 332, Height = 198, BaseWidth = 416, BaseHeight = 248, Overscan = 1f, Extent = 180f };
            Assert.That(MapRenderer.SameStillBase(true, 416, 248, pose, 180f, frame), Is.True, "same size, pose and extent reuses cached room base");
            Assert.That(MapRenderer.SameStillBase(false, 416, 248, pose, 180f, frame), Is.False, "no base forces redraw");
            Assert.That(MapRenderer.SameStillBase(true, 320, 124, pose, 180f, frame), Is.False, "resized target forces redraw");
            var turned = new MapPose(new Vector3(10, 2, -5), 135f, 52f, 120f, 30f);
            Assert.That(MapRenderer.SameStillBase(true, 416, 248, turned, 180f, frame), Is.False, "rotated yaw forces redraw");
            Assert.That(MapRenderer.SameStillBase(true, 416, 248, pose, 200f, frame), Is.False, "changed extent forces redraw");
        }

        [Test]
        public void MapStillBaseNoticesAPartThatMovedOrWasHidden()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var r = go.GetComponent<Renderer>();
                int at = MapRenderer.PartSignature(r);
                Assert.That(at, Is.Not.EqualTo(0), "a shown part has a signature");
                Assert.That(MapRenderer.PartSignature(r), Is.EqualTo(at), "nothing changed, same signature (the cached base is reused)");
                go.transform.position += new Vector3(0, 1.5f, 0);
                int moved = MapRenderer.PartSignature(r);
                Assert.That(moved, Is.Not.EqualTo(at), "a part that moved (a lift, a door) makes the still's base stale");
                go.transform.rotation = Quaternion.Euler(0, 90, 0);
                Assert.That(MapRenderer.PartSignature(r), Is.Not.EqualTo(moved), "a part that turned (a chest's lid) too");
                r.enabled = false;
                Assert.That(MapRenderer.PartSignature(r), Is.EqualTo(0), "a hidden part signs as none");
                Assert.That(MapRenderer.PartSignature(null), Is.EqualTo(0));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void RestoreIntoANewRoomKeepsTheRoomChangeForTheResumeFrame()
        {
            string source = File.ReadAllText(RuntimeFile(Path.Combine("Effects", "EffectDrawView.Rendering.cs")));
            int start = source.IndexOf("if (restore == RestoreAction.ClearForNewRoom)", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0));
            int end = source.IndexOf("return;", start, StringComparison.Ordinal);
            string block = source.Substring(start, end - start);
            Assert.That(block, Does.Not.Contain("_level ="),
                "the held frames must not take the new room's level, or the resume frame never sees levelChanged");
            Assert.That(block, Does.Contain("AtOneReset()"), "the room before's always-1x effects are not drawn over the new room");
        }

        [Test]
        public void ShutRailIsLaidOutWithTheRealLinesAndTheKeptStillFollowsIt()
        {
            // at UI scale 1.25 the place line wraps: a shut rail laid out with one blank line kept a 320x160 still and the
            // cold open drew 320x124 on its own frame
            string info = File.ReadAllText(RuntimeFile(Path.Combine("UI", "PauseInfoView.cs")));
            int start = info.IndexOf("internal void SyncClosedLayout(", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0));
            string sync = info.Substring(start, info.IndexOf("private void Lines(", start, StringComparison.Ordinal) - start);
            Assert.That(sync, Does.Contain("Lines(info)"), "the shut rail takes the lines an open would show");
            Assert.That(sync, Does.Contain("LayoutRevision++"), "a new layout tells the room map to measure its still again");
            Assert.That(sync, Does.Contain("_nextClosedRead"), "the lines are read at most once a second while shut");
            string map = File.ReadAllText(RuntimeFile(Path.Combine("Map", "MapView.cs")));
            Assert.That(map, Does.Contain("layout != _stillLayout"), "KeepStill re-measures when the shut rail's lines change");
            string ui = File.ReadAllText(RuntimeFile(Path.Combine("UI", "Ui.cs")));
            Assert.That(ui, Does.Contain("ReadClosedInfo = () => ReadPauseInfo(false)"),
                "the shut read does not make an automated run read the room");
        }

        [Test]
        public void BackdropPrepareSlotAllowsAtMostOneTargetPerFrame()
        {
            int last = -1;
            Assert.That(FFXU.Runtime.UI.PcMenuBackdrop.TryTakePrepareSlot(100, ref last), Is.True, "first backdrop takes frame 100");
            Assert.That(FFXU.Runtime.UI.PcMenuBackdrop.TryTakePrepareSlot(100, ref last), Is.False, "second backdrop yields on the same frame");
            Assert.That(FFXU.Runtime.UI.PcMenuBackdrop.TryTakePrepareSlot(101, ref last), Is.True, "next frame grants the next backdrop a slot");
            Assert.That(FFXU.Runtime.UI.PcMenuBackdrop.TryTakePrepareSlot(101, ref last), Is.False);
        }

        [Test]
        public void PauseViewSyncsClosedInfoLayoutAndMapViewKeepsStillPerRoom()
        {
            string pauseSrc = File.ReadAllText(RuntimeFile(Path.Combine("UI", "PauseView.cs")));
            Assert.That(pauseSrc, Does.Contain("_info.SyncClosedLayout(ReadClosedInfo)"), "closed PauseView must keep PauseInfoView laid out across window/UI-scale changes");
            string mapSrc = File.ReadAllText(RuntimeFile(Path.Combine("Map", "MapView.cs")));
            Assert.That(mapSrc, Does.Contain("_stillLevel"), "KeepStill must track the room so a room change warms its still off the open frame");
        }

        [Test]
        public void HiddenRestoreNeverSleepsAndHoldsOrClearsEffectsUntilFreshCapture()
        {
            Assert.That(FFXU.Runtime.Effects.EffectDrawView.PlanRestore(restorePending: true, wasWaiting: false, levelChanged: false),
                Is.EqualTo(FFXU.Runtime.Effects.EffectDrawView.RestoreAction.Hold), "same room holds last valid effects while restore is pending");
            Assert.That(FFXU.Runtime.Effects.EffectDrawView.PlanRestore(restorePending: true, wasWaiting: false, levelChanged: true),
                Is.EqualTo(FFXU.Runtime.Effects.EffectDrawView.RestoreAction.ClearForNewRoom), "new room clears old effects while restore is pending");
            Assert.That(FFXU.Runtime.Effects.EffectDrawView.PlanRestore(restorePending: false, wasWaiting: true, levelChanged: false),
                Is.EqualTo(FFXU.Runtime.Effects.EffectDrawView.RestoreAction.RefreshNow), "forces immediate decode once fresh VFX arrives");
            Assert.That(FFXU.Runtime.Effects.EffectDrawView.PlanRestore(restorePending: false, wasWaiting: false, levelChanged: false),
                Is.EqualTo(FFXU.Runtime.Effects.EffectDrawView.RestoreAction.Normal));

            string src = File.ReadAllText(RepoFile(Path.Combine("native", "ffx-unity-core", "src", "hidden.rs")));
            Assert.That(src, Does.Not.Contain("thread::sleep"), "hidden.rs must never sleep on Unity's main thread");
        }

        [Test]
        public void MapRendererRebindMaterialsResumesAnimatedTexturesAfterLookOrFoliageSwap()
        {
            var classicShader = Resources.Load<Shader>("ClassicMap");
            var mossShader = Resources.Load<Shader>("FloraMossMap");
            var pathShader = Resources.Load<Shader>("FloraPathMap");
            Assert.That(classicShader, Is.Not.Null);
            Assert.That(mossShader, Is.Not.Null);
            Assert.That(pathShader, Is.Not.Null);

            var mossMat = new Material(mossShader);
            var classicMat = new Material(classicShader);
            var pathMat = new Material(pathShader);
            var texA = new Texture2D(2, 2);
            var texB = new Texture2D(2, 2);
            var texC = new Texture2D(2, 2);
            var go = new GameObject("map-rebind-test");
            var mesh = new Mesh();
            mesh.SetVertices(new[] { Vector3.zero, Vector3.right * 10f, Vector3.forward * 10f });
            mesh.SetIndices(new[] { 0, 1, 2 }, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            try
            {
                mossMat.SetFloat("_DstBlend", 0); mossMat.SetFloat("_ZWrite", 1); mossMat.SetTexture("_Tex", texA);
                classicMat.SetFloat("_DstBlend", 0); classicMat.SetFloat("_ZWrite", 1); classicMat.SetTexture("_Tex", texA);
                pathMat.SetFloat("_DstBlend", 0); pathMat.SetFloat("_ZWrite", 1); pathMat.SetTexture("_Tex", texA);
                Assert.That(MapSurfaces.Of(pathMat), Is.EqualTo(SurfaceKind.Solid), "FloraPathMap must be drawn on the map");

                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mossMat;

                using var renderer = new MapRenderer();
                renderer.SetRoom(new Renderer[] { mr });
                Assert.That(renderer.RoomParts, Is.EqualTo(1));

                // Simulate F7 to Classic (or Foliage Off): renderer swaps back to Classic/Map, and TextureAnimations updates Classic/Map._Tex.
                mr.sharedMaterial = classicMat;
                classicMat.SetTexture("_Tex", texB);
                Assert.That(renderer.RefreshTextures(), Is.EqualTo(0), "before RebindMaterials, _textured still watches the old MossMap instance");

                Assert.That(renderer.RebindMaterials(), Is.EqualTo(1), "RebindMaterials rebinds to the live Classic/Map material and picks up texB");
                classicMat.SetTexture("_Tex", texC);
                Assert.That(renderer.RefreshTextures(), Is.EqualTo(1), "subsequent animated frames on Classic/Map propagate to the map");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(mossMat);
                UnityEngine.Object.DestroyImmediate(classicMat);
                UnityEngine.Object.DestroyImmediate(pathMat);
                UnityEngine.Object.DestroyImmediate(texA);
                UnityEngine.Object.DestroyImmediate(texB);
                UnityEngine.Object.DestroyImmediate(texC);
            }
        }

        [Test]
        public void BugReportCostsComputesMeanP95P99AndLongestAcrossAllThreeThreads()
        {
            var work = new System.Collections.Generic.List<double>();
            var render = new System.Collections.Generic.List<double>();
            var gpu = new System.Collections.Generic.List<double>();
            for (int i = 1; i <= 100; i++)
            {
                work.Add(i * 0.1);
                render.Add(i * 0.02);
                gpu.Add(i * 0.05);
            }
            var costs = new BugReports.Costs(1.0, 2.0, 3.0, 0.5, 0.8, 0.2, work, render, gpu, 500, 1.5, "", "box +3", "detail", 0, 0, 0, 10.0, 0.2);
            Assert.That(costs.Mean, Is.EqualTo(5.05).Within(0.01));
            Assert.That(costs.P95, Is.EqualTo(9.6).Within(0.01));
            Assert.That(costs.P99, Is.EqualTo(10.0).Within(0.01));
            Assert.That(costs.Longest, Is.EqualTo(10.0).Within(0.01));
            Assert.That(costs.RenderP99, Is.EqualTo(2.0).Within(0.01));
            Assert.That(costs.GpuP99, Is.EqualTo(5.0).Within(0.01));
            Assert.That(costs.Line(), Does.Contain("p99 10.000"));
            Assert.That(costs.Line(), Does.Contain("render thread mean"));
            Assert.That(costs.Line(), Does.Contain("GPU mean"));
        }

        [Test]
        public void BugReportPrepareAndEncodePngRunsOnWorkerThreadWithFlipAndOpaqueAlpha()
        {
            // 2x2 RGBA: row 0 = red with alpha 10, row 1 = blue with alpha 20.
            var pixels = new NativeArray<byte>(2 * 2 * 4, Allocator.Persistent);
            try
            {
                byte[] init =
                {
                    255, 0, 0, 10,   255, 0, 0, 10,
                    0, 0, 255, 20,   0, 0, 255, 20,
                };
                pixels.CopyFrom(init);
                using var kept = System.Threading.Tasks.Task.Run(() => BugReports.PrepareAndEncodePng(pixels, 2, 2, flip: true))
                    .GetAwaiter().GetResult();
                var png = new byte[kept.Length];
                NativeArray<byte>.Copy(kept.Bytes, png, png.Length);
                Assert.That(png, Is.Not.Null.And.Length.GreaterThan(8));
                // PNG magic signature
                Assert.That(png[0], Is.EqualTo(0x89));
                Assert.That(png[1], Is.EqualTo((byte)'P'));
                Assert.That(png[2], Is.EqualTo((byte)'N'));
                Assert.That(png[3], Is.EqualTo((byte)'G'));
                // Row 0 and row 1 swapped in-place and alpha forced to 255.
                Assert.That(pixels[0], Is.EqualTo(0));
                Assert.That(pixels[2], Is.EqualTo(255));
                Assert.That(pixels[3], Is.EqualTo(255));
                Assert.That(pixels[8], Is.EqualTo(255));
                Assert.That(pixels[10], Is.EqualTo(0));
                Assert.That(pixels[11], Is.EqualTo(255));
            }
            finally
            {
                pixels.Dispose();
            }
        }

        [Test]
        public void SaveThumbnailOpaqueForcesAlphaInNativeArray()
        {
            var pixels = new NativeArray<byte>(new byte[] { 10, 20, 30, 0, 40, 50, 60, 128 }, Allocator.Persistent);
            try
            {
                FFXU.Runtime.Saves.SaveThumbnail.Opaque(pixels);
                Assert.That(pixels.ToArray(), Is.EqualTo(new byte[] { 10, 20, 30, 255, 40, 50, 60, 255 }));
            }
            finally
            {
                pixels.Dispose();
            }
        }
    }
}
