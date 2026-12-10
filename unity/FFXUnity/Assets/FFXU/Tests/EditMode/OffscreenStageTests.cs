// FFXU (lane B160, battle-fixes): offscreen model stages never draw inside another render's inverted culling.
#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// The rules in <see cref="OffscreenStage"/> and <see cref="OffscreenCameraGlobals"/>: offscreen model stages never
    /// draw inside an inverted or non-world camera render (lane B160), and every offscreen pass that draws scene shaders
    /// before URP's <c>SetupRenderGraphCameraProperties</c> sets its own per-camera URP shader globals (lane B204).
    /// </summary>
    public sealed class OffscreenStageTests
    {
        [Test]
        public void AStageNeverDrawsInsideAnInvertedRender()
        {
            Assert.IsFalse(OffscreenStage.MayDraw(invertedCulling: true, worldCameraOn: true, worldCameraInRender: true));
            Assert.IsFalse(OffscreenStage.MayDraw(invertedCulling: true, worldCameraOn: false, worldCameraInRender: false));
        }

        [Test]
        public void WhileTheWorldCameraIsOnAStageWaitsForItsRender()
        {
            Assert.IsFalse(OffscreenStage.MayDraw(false, worldCameraOn: true, worldCameraInRender: false), "the mirror's render");
            Assert.IsTrue(OffscreenStage.MayDraw(false, worldCameraOn: true, worldCameraInRender: true), "the world's render");
        }

        [Test]
        public void WhileTheWorldCameraRestsAnyUprightRenderCarriesTheDraw()
        {
            Assert.IsTrue(OffscreenStage.MayDraw(false, worldCameraOn: false, worldCameraInRender: false));
        }

        [Test]
        public void TheLiveCheckReadsTheInvertedCullingFlag()
        {
            bool saved = GL.invertCulling;
            try
            {
                var none = new List<Camera>();
                GL.invertCulling = true;
                Assert.IsFalse(OffscreenStage.MayDrawNow(none), "inverted culling");
                GL.invertCulling = false;
                // in EditMode there is no world camera: any upright render may draw
                if (FFXU.Runtime.StateView3D.ClassicCamera == null) Assert.IsTrue(OffscreenStage.MayDrawNow(none), "upright");
            }
            finally { GL.invertCulling = saved; }
        }

        // review (B160): the class, not the instance: every runtime stage that draws into its own target from
        // beginContextRendering (spoils, encounter preview, portraits, the party picker) takes the rule; a new one
        // that does not fails here
        [Test]
        public void EveryContextRenderingStageTakesTheRule()
        {
            string runtime = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var missing = new List<string>();
            int stages = 0;
            foreach (var file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                if (!text.Contains("beginContextRendering +=") || !text.Contains("context.ExecuteCommandBuffer")
                    || !text.Contains("SetRenderTarget(")) continue;
                stages++;
                if (!text.Contains("OffscreenStage.Allow(")) missing.Add(Path.GetFileName(file));
            }
            Assert.That(stages, Is.GreaterThanOrEqualTo(4), "the stages are found (spoils, preview, portraits, picker)");
            Assert.That(missing, Is.Empty, "stages drawing in any render, the water mirror's inverted one included");
        }

        // lane B204 (mirror-params): the class, not the instance: every offscreen pass that draws scene shaders before
        // URP's SetupRenderGraphCameraProperties (RenderPassEvent.BeforeRendering passes, beginContextRendering stages,
        // and the loading/fire offscreen drawers) sets its own URP per-camera globals via OffscreenCameraGlobals.
        [Test]
        public void EveryPreCameraSetupOffscreenPassSetsCameraGlobals()
        {
            string runtime = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var missing = new List<string>();
            int checkedFiles = 0;
            foreach (var file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (name == "OffscreenCameraGlobals.cs") continue;
                string text = File.ReadAllText(file);
                bool preCameraGraphPass = Regex.IsMatch(text, @"\bRenderPassEvent\.BeforeRendering\b");
                bool contextStage = text.Contains("beginContextRendering +=")
                    && text.Contains("context.ExecuteCommandBuffer")
                    && text.Contains("SetRenderTarget(");
                bool directSceneStage = text.Contains("Graphics.ExecuteCommandBuffer(")
                    && (text.Contains("DrawRenderer(") || text.Contains("DrawMesh("))
                    && text.Contains("SetRenderTarget(");
                if (!preCameraGraphPass && !contextStage && !directSceneStage) continue;
                checkedFiles++;
                if (!text.Contains("OffscreenCameraGlobals.Apply(")) missing.Add(name);
            }
            Assert.That(checkedFiles, Is.GreaterThanOrEqualTo(8),
                "found MirrorPass, spoils, preview, portraits, party picker, loading showcase, fire screen probe and map renderer");
            Assert.That(missing, Is.Empty,
                "every pre-camera-setup offscreen pass must set URP per-camera shader globals via OffscreenCameraGlobals");
        }

        // lane B207 (small-leftovers): the class, not the instance: every offscreen pass that sets its own camera globals
        // draws scene shaders whose RoomSceneryClip/SeeThroughClip read the room's _FfxuSceneryBounds/_ffxu_see_from
        // through the pass's own screen UV, so each one zeroes them for its draws and gives them back after
        // (OffscreenRoomClip). The water mirror is the one exception: the clip skips itself under _FfxuWaterMirror.
        [Test]
        public void EveryOffscreenPassIsImmuneToTheRoomsScreenClips()
        {
            string runtime = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var missing = new List<string>();
            int checkedFiles = 0;
            foreach (var file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (name == "OffscreenCameraGlobals.cs" || name == "OffscreenRoomClip.cs") continue;
                string text = File.ReadAllText(file);
                if (!text.Contains("OffscreenCameraGlobals.Apply(")) continue;
                checkedFiles++;
                if (name == "WaterRuntime.cs")
                {
                    Assert.That(text, Does.Contain("cmd.SetGlobalFloat(MirrorId, 1f)"), "the mirror draws under _FfxuWaterMirror");
                    continue;
                }
                int begins = Regex.Matches(text, @"OffscreenRoomClip\.Begin\(").Count;
                int ends = Regex.Matches(text, @"OffscreenRoomClip\.End\(").Count;
                if (begins == 0 || begins != ends) missing.Add($"{name} (Begin {begins}, End {ends})");
            }
            Assert.That(checkedFiles, Is.GreaterThanOrEqualTo(8),
                "found spoils, preview, portraits, party picker, loading showcase, fire screen probe, map renderer and water");
            Assert.That(missing, Is.Empty, "offscreen passes still clipped by the room's see-through circle or 2D painting edge");
        }

        [Test]
        public void TheRoomClipIsOffForTheStageAndGivenBackAfter()
        {
            var bounds = new Vector4(-0.76f, 0.76f, -2f, 2f);
            var seeFrom = new Vector4(1f, 2f, 3f, 0.4f);
            var savedBounds = Shader.GetGlobalVector(OffscreenRoomClip.SceneryBoundsId);
            var savedSee = Shader.GetGlobalVector(OffscreenRoomClip.SeeFromId);
            var cmd = new UnityEngine.Rendering.CommandBuffer { name = "OffscreenRoomClip test" };
            try
            {
                Shader.SetGlobalVector(OffscreenRoomClip.SceneryBoundsId, bounds);
                Shader.SetGlobalVector(OffscreenRoomClip.SeeFromId, seeFrom);
                var saved = OffscreenRoomClip.Begin(cmd);
                Assert.That(saved.SceneryBounds, Is.EqualTo(bounds));
                Assert.That(saved.SeeFrom, Is.EqualTo(seeFrom));
                Graphics.ExecuteCommandBuffer(cmd);
                // zero is "off" in both shaders: rightX <= leftX for the bounds, radius (w) 0 for the circle
                Assert.That(Shader.GetGlobalVector(OffscreenRoomClip.SceneryBoundsId), Is.EqualTo(Vector4.zero));
                Assert.That(Shader.GetGlobalVector(OffscreenRoomClip.SeeFromId), Is.EqualTo(Vector4.zero));
                cmd.Clear();
                OffscreenRoomClip.End(cmd, in saved);
                Graphics.ExecuteCommandBuffer(cmd);
                Assert.That(Shader.GetGlobalVector(OffscreenRoomClip.SceneryBoundsId), Is.EqualTo(bounds), "the room's painting edge back");
                Assert.That(Shader.GetGlobalVector(OffscreenRoomClip.SeeFromId), Is.EqualTo(seeFrom), "the room's circle back");
                FFXU.Tests.Allocations.None("OffscreenRoomClip Begin/End", () =>
                {
                    cmd.Clear();
                    var s = OffscreenRoomClip.Begin(cmd);
                    OffscreenRoomClip.End(cmd, in s);
                });
            }
            finally
            {
                cmd.Release();
                Shader.SetGlobalVector(OffscreenRoomClip.SceneryBoundsId, savedBounds);
                Shader.SetGlobalVector(OffscreenRoomClip.SeeFromId, savedSee);
            }
        }

        // lane B207 review: a beginContextRendering stage captures _ffxu_see_from before beginCameraRendering runs, so
        // its buffered OffscreenRoomClip.End runs at context.Submit() with the previous frame's (or zero) vector.
        // Recording SeeThroughFade on context in beginCameraRendering ensures the camera renders with the current frame's
        // _ffxu_see_from (and zero for non-world cameras) without allocating per frame.
        [Test]
        public void SeeThroughFadeRecordedOnContextOverridesStaleStageRestore()
        {
            var worldGo = new GameObject("OffscreenStageTests world cam");
            var otherGo = new GameObject("OffscreenStageTests other cam");
            var savedSee = Shader.GetGlobalVector(OffscreenRoomClip.SeeFromId);
            var stageCmd = new UnityEngine.Rendering.CommandBuffer { name = "stage" };
            var seeCmd = new UnityEngine.Rendering.CommandBuffer { name = "see-through" };
            try
            {
                var worldCam = worldGo.AddComponent<Camera>();
                var otherCam = otherGo.AddComponent<Camera>();
                worldCam.transform.SetPositionAndRotation(new Vector3(0f, 15f, -40f), Quaternion.identity);
                var stale = new Vector4(99f, 99f, 99f, 0.2f);
                Shader.SetGlobalVector(OffscreenRoomClip.SeeFromId, stale);

                // LateUpdate: SeeThroughFade computes this frame's circle without pushing _ffxu_see_from yet.
                FFXU.Runtime.Cameras.SeeThroughFade.Set(worldCam, worldCam.transform.position,
                    new Vector3(0f, 12f, 0f), feetY: 0f, leaderHeight: 16.8f, FFXU.Runtime.Cameras.SeeThroughSize.Normal);
                var current = FFXU.Runtime.Cameras.SeeThroughFade.ValueFor(worldCam);
                Assert.That(current.w, Is.GreaterThan(0f), "see-through active for world camera");
                Assert.That(FFXU.Runtime.Cameras.SeeThroughFade.ValueFor(otherCam), Is.EqualTo(Vector4.zero), "off for other cameras");

                // beginContextRendering: stage buffers Begin + End, capturing the stale pre-camera value.
                var saved = OffscreenRoomClip.Begin(stageCmd);
                Assert.That(saved.SeeFrom, Is.EqualTo(stale));
                OffscreenRoomClip.End(stageCmd, in saved);

                // beginCameraRendering: immediate Shader.SetGlobalVector runs first, and SeeThroughFade records on context.
                Shader.SetGlobalVector(OffscreenRoomClip.SeeFromId, current);
                FFXU.Runtime.Cameras.SeeThroughFade.RecordForCamera(seeCmd, worldCam);

                // context.Submit(): stageCmd runs first (clobbering _ffxu_see_from back to stale), then seeCmd restores current.
                Graphics.ExecuteCommandBuffer(stageCmd);
                Assert.That(Shader.GetGlobalVector(OffscreenRoomClip.SeeFromId), Is.EqualTo(stale), "buffered End ran with stale value");
                Graphics.ExecuteCommandBuffer(seeCmd);
                Assert.That(Shader.GetGlobalVector(OffscreenRoomClip.SeeFromId), Is.EqualTo(current), "context-recorded SeeThroughFade wins");

                // Other camera gets zero even after stageCmd.
                seeCmd.Clear();
                FFXU.Runtime.Cameras.SeeThroughFade.RecordForCamera(seeCmd, otherCam);
                Graphics.ExecuteCommandBuffer(seeCmd);
                Assert.That(Shader.GetGlobalVector(OffscreenRoomClip.SeeFromId), Is.EqualTo(Vector4.zero));

                FFXU.Tests.Allocations.None("SeeThroughFade RecordForCamera", () =>
                {
                    seeCmd.Clear();
                    FFXU.Runtime.Cameras.SeeThroughFade.RecordForCamera(seeCmd, worldCam);
                });
            }
            finally
            {
                FFXU.Runtime.Cameras.SeeThroughFade.Off();
                stageCmd.Release();
                seeCmd.Release();
                Shader.SetGlobalVector(OffscreenRoomClip.SeeFromId, savedSee);
                UnityEngine.Object.DestroyImmediate(worldGo);
                UnityEngine.Object.DestroyImmediate(otherGo);
            }
        }

        [Test]
        public void OffscreenCameraGlobalsMatchesUrpScreenProjectionAndZBufferMath()
        {
            // Screen params & screen size match URP ScriptableRenderer.SetPerCameraShaderVariables
            var sp = OffscreenCameraGlobals.ScreenParamsOf(640, 360);
            Assert.That(sp.x, Is.EqualTo(640f));
            Assert.That(sp.y, Is.EqualTo(360f));
            Assert.That(sp.z, Is.EqualTo(1f + 1f / 640f).Within(1e-6f));
            Assert.That(sp.w, Is.EqualTo(1f + 1f / 360f).Within(1e-6f));

            var ss = OffscreenCameraGlobals.ScreenSizeOf(640, 360);
            Assert.That(ss.x, Is.EqualTo(640f));
            Assert.That(ss.y, Is.EqualTo(360f));
            Assert.That(ss.z, Is.EqualTo(1f / 640f).Within(1e-6f));
            Assert.That(ss.w, Is.EqualTo(1f / 360f).Within(1e-6f));

            // Projection params flip sign matches yFlipped (Vulkan/DX RT = -1, GL = +1)
            var ppFlip = OffscreenCameraGlobals.ProjectionParamsOf(0.5f, 5000f, yFlipped: true);
            Assert.That(ppFlip.x, Is.EqualTo(-1f));
            Assert.That(ppFlip.y, Is.EqualTo(0.5f));
            Assert.That(ppFlip.z, Is.EqualTo(5000f));
            Assert.That(ppFlip.w, Is.EqualTo(1f / 5000f).Within(1e-7f));
            Assert.That(OffscreenCameraGlobals.ProjectionParamsOf(0.5f, 5000f, yFlipped: false).x, Is.EqualTo(1f));

            // ZBufferParams: LinearEyeDepth(raw, zb) = 1 / (zb.z * raw + zb.w) recovers near & far for both Z conventions
            const float near = 0.5f, far = 2000f;
            var zbFwd = OffscreenCameraGlobals.ZBufferParamsOf(near, far, reversedZ: false);
            Assert.That(1f / (zbFwd.z * 0f + zbFwd.w), Is.EqualTo(near).Within(1e-3f), "forward Z raw=0 -> near");
            Assert.That(1f / (zbFwd.z * 1f + zbFwd.w), Is.EqualTo(far).Within(0.5f), "forward Z raw=1 -> far (float32 cancellation at 4000:1)");

            var zbRev = OffscreenCameraGlobals.ZBufferParamsOf(near, far, reversedZ: true);
            Assert.That(1f / (zbRev.z * 1f + zbRev.w), Is.EqualTo(near).Within(1e-3f), "reversed Z raw=1 -> near");
            Assert.That(1f / (zbRev.z * 0f + zbRev.w), Is.EqualTo(far).Within(0.5f), "reversed Z raw=0 -> far (float32 cancellation at 4000:1)");

            // Ortho params and ScaleBiasRt
            Assert.That(OffscreenCameraGlobals.OrthoParamsOf(false, 5f, 1.5f), Is.EqualTo(Vector4.zero));
            Assert.That(OffscreenCameraGlobals.OrthoParamsOf(true, 5f, 1.5f), Is.EqualTo(new Vector4(7.5f, 5f, 0f, 1f)));
            Assert.That(OffscreenCameraGlobals.ScaleBiasRtOf(true), Is.EqualTo(new Vector4(-1f, 1f, -1f, 1f)));
            Assert.That(OffscreenCameraGlobals.ScaleBiasRtOf(false), Is.EqualTo(new Vector4(1f, 0f, 1f, 1f)));
        }

        [Test]
        public void OffscreenCameraGlobalsComputesTimeMatricesAndFrustumPlanes()
        {
            // Time vectors (including paused dt = 0: finite, no NaN/Infinity)
            OffscreenCameraGlobals.TimeVectorsOf(12f, 0f, 0f,
                out var t, out var sinT, out var cosT, out var dt, out var tp, out var lastTp);
            Assert.That(t.y, Is.EqualTo(12f).Within(1e-5f));
            Assert.That(t.x, Is.EqualTo(12f / 20f).Within(1e-5f));
            Assert.That(sinT.w, Is.EqualTo(Mathf.Sin(12f)).Within(1e-5f));
            Assert.That(cosT.w, Is.EqualTo(Mathf.Cos(12f)).Within(1e-5f));
            Assert.That(dt, Is.EqualTo(Vector4.zero), "paused dt=0 stays finite");
            Assert.That(tp.x, Is.EqualTo(12f));
            Assert.That(lastTp.x, Is.EqualTo(12f));

            OffscreenCameraGlobals.TimeVectorsOf(10f, 0.016f, 0.02f,
                out _, out _, out _, out dt, out tp, out lastTp);
            Assert.That(dt.y, Is.EqualTo(1f / 0.016f).Within(1e-3f));
            Assert.That(dt.w, Is.EqualTo(1f / 0.02f).Within(1e-3f));
            Assert.That(lastTp.x, Is.EqualTo(10f - 0.016f).Within(1e-5f));

            // Reflected mirror view + perspective projection: inverse matrices satisfy M * M^-1 == I
            var eye = new Vector3(10f, -15f, -30f);
            var view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f))
                * Matrix4x4.TRS(eye, Quaternion.Euler(20f, 35f, 0f), Vector3.one).inverse
                * FFXU.Runtime.Looks.Water.WaterRules.Mirror(5f);
            var proj = Matrix4x4.Perspective(60f, 21f / 9f, 0.5f, 4000f);
            var p = new OffscreenCameraGlobals.Params(view, proj, eye, 0.5f, 4000f, 860, 360, 1, 10f, 0.016f, 0.016f);
            var r = new OffscreenCameraGlobals.Resolved(in p, yFlipped: true, reversedZ: true);

            Assert.That(r.WorldSpaceCameraPos, Is.EqualTo(new Vector4(eye.x, eye.y, eye.z, 0f)));
            Assert.That(r.ScreenParams.x, Is.EqualTo(860f));
            Assert.That(r.ScreenParams.y, Is.EqualTo(360f));
            Assert.That(r.AlphaToMaskAvailable, Is.EqualTo(0f));

            AssertIdentity(r.View * r.InverseView, 1e-4f, "V * InvV");
            AssertIdentity(r.GpuProjection * r.InverseProjection, 1e-3f, "GpuP * InvP");
            AssertIdentity(r.WorldToCamera * r.CameraToWorld, 1e-4f, "W2C * C2W");
            AssertIdentity(r.GpuProjection * r.View * r.InverseViewProjection, 1e-3f, "VP * InvVP");

            var planes = new Plane[6];
            var clipPlanes = new Vector4[6];
            // Standard upright perspective camera at origin looking down +Z (camera forward = -Z in view space)
            var uprightView = Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
            OffscreenCameraGlobals.FillFrustumPlanes(in proj, in uprightView, planes, clipPlanes);
            var inside = new Vector3(0f, 0f, 50f);
            var behindNear = new Vector3(0f, 0f, 0.1f);
            for (int i = 0; i < 6; i++)
            {
                var n = new Vector3(clipPlanes[i].x, clipPlanes[i].y, clipPlanes[i].z);
                Assert.That(n.magnitude, Is.EqualTo(1f).Within(1e-3f), $"frustum plane {i} normal unit length");
                float distInside = Vector3.Dot(n, inside) + clipPlanes[i].w;
                Assert.That(distInside, Is.GreaterThan(0f), $"frustum plane {i} contains inside point");
            }
            // Plane 4 is the near plane in Unity's GeometryUtility.CalculateFrustumPlanes convention
            var nearN = new Vector3(clipPlanes[4].x, clipPlanes[4].y, clipPlanes[4].z);
            Assert.That(Vector3.Dot(nearN, behindNear) + clipPlanes[4].w, Is.LessThan(0f),
                "near frustum plane rejects a point closer than near clip");
        }

        private static void AssertIdentity(Matrix4x4 m, float tol, string label)
        {
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    Assert.That(m[r, c], Is.EqualTo(r == c ? 1f : 0f).Within(tol), $"{label}[{r},{c}]");
        }
    }
}
