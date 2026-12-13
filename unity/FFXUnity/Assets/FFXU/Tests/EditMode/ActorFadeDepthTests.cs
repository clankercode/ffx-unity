// FFXU (lane B249 farplane-look): the actor fade's depth pre-pass: a faded character blends its front surface only.
using System.Collections.Generic;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    public sealed class ActorFadeDepthTests
    {
        private readonly List<Object> _keep = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _keep) if (o != null) Object.DestroyImmediate(o);
            _keep.Clear();
            Assert.That(ActorFadeDepth.Active, Is.EqualTo(0), "no faded character is left holding a slot");
            Assert.That(ActorFadeDepth.Hooked, Is.False, "nothing is hooked while no character fades");
        }

        /// <summary>A quad across the view at depth <paramref name="z"/> (view space: in front of the camera is negative).</summary>
        private (GameObject Go, Mesh Mesh, MeshRenderer Renderer) Quad(string name, float z, GameObject parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform);
            var mesh = new Mesh { name = name };
            mesh.vertices = new[] { new Vector3(-.5f, -.5f, z), new Vector3(.5f, -.5f, z), new Vector3(.5f, .5f, z), new Vector3(-.5f, .5f, z) };
            mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(Shader.Find("FFXU/Classic/Character")) { name = name };
            renderer.sharedMaterial.SetFloat("_Cull", 0f);
            _keep.Add(mesh);
            _keep.Add(renderer.sharedMaterial);
            _keep.Add(go);
            return (go, mesh, renderer);
        }

        /// <summary>Every shader a faded character's material can have draws the pre-pass; one without it would be tested
        /// by nothing (and so show its inner layers again) or read a depth nobody drew.</summary>
        [Test]
        public void EveryShaderWithAnActorAlphaHasTheFadeDepthPass()
        {
            int found = 0;
            foreach (var info in UnityEditor.ShaderUtil.GetAllShaderInfo())
            {
                if (!info.name.StartsWith("FFXU/", System.StringComparison.Ordinal)) continue;
                var shader = Shader.Find(info.name);
                if (shader == null) continue;
                var probe = new Material(shader);
                bool has = probe.HasProperty("_ActorAlpha");
                int pass = probe.FindPass(ActorFadeDepth.PassName);
                Object.DestroyImmediate(probe);
                if (!has) continue;
                found++;
                Assert.That(pass, Is.GreaterThanOrEqualTo(0), info.name);
            }
            Assert.That(found, Is.GreaterThanOrEqualTo(2), "the character and the cloth shader at least");
            Assert.That(Shader.Find("FFXU/ActorFadeDepthClear"), Is.Not.Null, "the clear shader is in Resources");
        }

        /// <summary>Lane B262: the fade depth is full resolution and matches the colour target 1:1 (half-res left
        /// dark double-blended specks on faded silhouettes).</summary>
        [Test]
        public void FadeDepthTargetIsFullResolutionAndMatchesTheColourTarget()
        {
            Assert.That(ActorFadeDepth.TargetSize(1280, 720), Is.EqualTo(new Vector2Int(1280, 720)));
            Assert.That(ActorFadeDepth.TargetSize(1920, 1080), Is.EqualTo(new Vector2Int(1920, 1080)));
            Assert.That(ActorFadeDepth.TargetSize(1279, 719), Is.EqualTo(new Vector2Int(1279, 719)));
            Assert.That(ActorFadeDepth.TargetSize(0, -4), Is.EqualTo(new Vector2Int(1, 1)));
            Assert.That(ActorFadeDepth.SizeMatches(1280, 720, 1280, 720), Is.True, "exact full-res match");
            Assert.That(ActorFadeDepth.SizeMatches(640, 360, 1280, 720), Is.False, "half-res must not match full-res");
            Assert.That(ActorFadeDepth.SizeMatches(1280, 719, 1280, 720), Is.False, "height mismatch rejected");
            Assert.That(ActorFadeDepth.SizeMatches(1279, 720, 1280, 720), Is.False, "width mismatch rejected");
        }

        /// <summary>Lane B269 (B262 follow-up a): Prepare allocates at full resolution, skips rebuild when unchanged,
        /// rebuilds at the new full resolution on a size change, and retires/releases the old target.</summary>
        [Test]
        public void PrepareRebuildsFullResolutionTargetOnSizeChangeAndRetiresOldOne()
        {
            var camGo = new GameObject("ActorFadeDepthTests camera");
            _keep.Add(camGo);
            var cam = camGo.AddComponent<Camera>();
            int slot = -1;
            try
            {
                ActorFadeDepth.ResetForTest();
                ActorFadeDepth.SupportedForTest = true;
                slot = ActorFadeDepth.Take(System.Array.Empty<ActorFadeDepth.Draw>());
                Assert.That(slot, Is.GreaterThanOrEqualTo(0), "slot acquired");

                int v0 = ActorFadeDepth.Version;
                ActorFadeDepth.NoteSizeForTest(1280, 720);
                ActorFadeDepth.Prepare(cam);
                var first = ActorFadeDepth.Texture(slot);
                Assert.That(first, Is.Not.Null, "initial target created");
                Assert.That(first.width, Is.EqualTo(1280), "initial width is full resolution");
                Assert.That(first.height, Is.EqualTo(720), "initial height is full resolution");
                Assert.That(ActorFadeDepth.Version, Is.EqualTo(v0 + 1), "version increments on initial allocation");
                Assert.That(ActorFadeDepth.RetiredCountForTest, Is.EqualTo(0), "nothing retired on initial allocation");

                // Unchanged size must keep the existing target and retire nothing.
                ActorFadeDepth.Prepare(cam);
                Assert.That(ActorFadeDepth.Texture(slot), Is.SameAs(first), "unchanged size keeps existing target");
                Assert.That(ActorFadeDepth.Version, Is.EqualTo(v0 + 1), "unchanged size keeps version");
                Assert.That(ActorFadeDepth.RetiredCountForTest, Is.EqualTo(0), "unchanged size retires nothing");

                // Size change must allocate a new full-resolution target and retire the old one.
                ActorFadeDepth.NoteSizeForTest(1920, 1080);
                ActorFadeDepth.Prepare(cam);
                var resized = ActorFadeDepth.Texture(slot);
                Assert.That(resized, Is.Not.Null, "resized target created");
                Assert.That(resized, Is.Not.SameAs(first), "size change allocates a new target");
                Assert.That(resized.width, Is.EqualTo(1920), "resized width matches new full resolution");
                Assert.That(resized.height, Is.EqualTo(1080), "resized height matches new full resolution");
                Assert.That(ActorFadeDepth.Version, Is.EqualTo(v0 + 2), "version increments on size change");
                Assert.That(ActorFadeDepth.RetiredCountForTest, Is.EqualTo(1), "old target queued for retirement");

                // After RetireFrames (4) further Prepare calls, the retired target is released and destroyed.
                for (int i = 0; i < 4; i++) ActorFadeDepth.Prepare(cam);
                Assert.That(ActorFadeDepth.RetiredCountForTest, Is.EqualTo(0), "retired target drained after RetireFrames");
                Assert.That(first == null, Is.True, "old RenderTexture destroyed once retired");
            }
            finally
            {
                if (slot >= 0) ActorFadeDepth.Release(slot);
                ActorFadeDepth.ResetForTest();
            }
        }

        /// <summary>Review (B249): the front-surface rule is the Remastered look's; Classic reads no depth (F7 live).</summary>
        [Test]
        public void OnlyTheRemasteredLookReadsTheFadeDepth()
        {
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: true, pinned: false);
                Assert.That(ActorFadeDepth.ReadsDepth, Is.False, "Classic draws every layer of a faded model");
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                Assert.That(ActorFadeDepth.ReadsDepth, Is.True, "Remastered draws a faded model's front surface only");
            }
            finally { FFXU.Runtime.Looks.LiveLook.ForgetForTest(); }
        }

        [Test]
        public void AFadedModelTakesADepthSlotForItsOpaquePartsAndGivesItBack()
        {
            if (!ActorFadeDepth.Supported) Assert.Ignore("no R32F depth texture with a min blend on this device (the Editor's null device has none)");
            var root = new GameObject("fade root");
            _keep.Add(root);
            var (_, _, nearR) = Quad("near", -1f, root);
            var (_, _, farR) = Quad("far", -2f, root);
            var card = Quad("card", -.5f, root);
            card.Renderer.sharedMaterial.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            var fader = new ActorFader();
            try
            {
                fader.Apply(root, .5f);
                if (ActorFadeDepth.Supported)
                {
                    Assert.That(ActorFadeDepth.Active, Is.EqualTo(1), "the opaque parts go to the depth pre-pass");
                    Assert.That(nearR.sharedMaterial.GetFloat(ActorFadeDepth.OnId), Is.EqualTo(1f));
                    Assert.That(farR.sharedMaterial.GetFloat(ActorFadeDepth.OnId), Is.EqualTo(1f));
                    Assert.That(card.Renderer.sharedMaterial.GetFloat(ActorFadeDepth.OnId), Is.EqualTo(1f), "a card reads the depth too");
                    Assert.That(card.Renderer.sharedMaterial.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha), "and keeps its own blend");
                }
                fader.Apply(root, 1f);
                Assert.That(ActorFadeDepth.Active, Is.EqualTo(0));
                Assert.That(ActorFadeDepth.Hooked, Is.False);
            }
            finally { fader.Dispose(); }
            }

        /// <summary>
        /// The depth of a faded character keeps its nearest surface whichever way round the surfaces come (a clear,
        /// then a min blend), and the front pass drops a fragment that stands behind that surface only while it reads
        /// the depth: a far surface is drawn over the near one's depth with the test off (it shows) and on (nothing).
        /// </summary>
        [Test]
        public void TheDepthKeepsTheNearestSurfaceAndTheFrontPassDropsWhatStandsBehindIt()
        {
            if (!ActorFadeDepth.Supported) Assert.Ignore("no R32F depth texture with a min blend on this device (the Editor's null device has none)");
            var root = new GameObject("fade root");
            _keep.Add(root);
            var (_, nearMesh, nearR) = Quad("near", -1f, root);
            var (_, farMesh, farR) = Quad("far", -2f, root);
            // scaled three times (so at z -3 and -6) both cover the whole 16x16 target: whatever texel the front pass
            // reads holds one of them
            foreach (var mesh in new[] { nearMesh, farMesh })
            {
                var v = mesh.vertices;
                for (int k = 0; k < v.Length; k++) v[k] *= 3f;
                mesh.vertices = v;
            }
            var fader = new ActorFader();
            try
            {
                fader.Apply(root, .5f);
                var nearClone = nearR.sharedMaterial;
                var farClone = farR.sharedMaterial;
                int depthPass = nearClone.FindPass(ActorFadeDepth.PassName);
                Assert.That(depthPass, Is.GreaterThanOrEqualTo(0), "the fade clone draws the depth pass");
                var clear = new Material(Shader.Find("FFXU/ActorFadeDepthClear")) { name = "test clear" };
                _keep.Add(clear);
                clear.SetFloat("_FaderDepthClear", 1e30f);
                var depth = Target(GraphicsFormat.R32_SFloat);
                var colour = Target(GraphicsFormat.R8G8B8A8_UNorm);
                farClone.SetFloat("_ActorAlpha", 1f);
                farClone.SetTexture(ActorFadeDepth.DepthId, depth);

                CommandBuffer Begin()
                {
                    var cmd = new CommandBuffer();
                    // an SRP shader reads the view matrix from unity_MatrixV, which URP sets beside the built-ins
                    // (RenderPipeline.SetViewAndProjectionMatrices): so does this
                    Matrix4x4 view = Matrix4x4.identity, projection = Matrix4x4.Ortho(-1, 1, -1, 1, .1f, 10f);
                    cmd.SetViewProjectionMatrices(view, projection);
                    cmd.SetGlobalMatrix("unity_MatrixV", view);
                    cmd.SetGlobalMatrix("unity_MatrixInvV", view);
                    cmd.SetGlobalMatrix("unity_MatrixVP", projection * view);
                    cmd.SetGlobalMatrix("unity_MatrixInvVP", (projection * view).inverse);
                    cmd.SetGlobalVector("_ScreenParams", new Vector4(16, 16, 1 + 1f / 16, 1 + 1f / 16));
                    cmd.SetRenderTarget(depth);
                    cmd.ClearRenderTarget(false, true, Color.clear);
                    cmd.DrawProcedural(Matrix4x4.identity, clear, 0, MeshTopology.Triangles, 3, 1);
                    return cmd;
                }

                // the depth pass in one order (the far surface first or last), then one surface's front pass over it:
                // the centre's red. (ReadPixels cannot read the depth's R32F, so the front pass is what reports it.)
                float Front(bool depthFarFirst, bool frontIsFar, bool tested)
                {
                    var cmd = Begin();
                    if (depthFarFirst)
                    {
                        cmd.DrawMesh(farMesh, Matrix4x4.identity, farClone, 0, depthPass);
                        cmd.DrawMesh(nearMesh, Matrix4x4.identity, nearClone, 0, depthPass);
                    }
                    else
                    {
                        cmd.DrawMesh(nearMesh, Matrix4x4.identity, nearClone, 0, depthPass);
                        cmd.DrawMesh(farMesh, Matrix4x4.identity, farClone, 0, depthPass);
                    }
                    nearClone.SetFloat(ActorFadeDepth.OnId, tested ? 1f : 0f);
                    farClone.SetFloat(ActorFadeDepth.OnId, tested ? 1f : 0f);
                    cmd.SetRenderTarget(colour);
                    cmd.ClearRenderTarget(false, true, Color.black);
                    cmd.DrawMesh(frontIsFar ? farMesh : nearMesh, Matrix4x4.identity, frontIsFar ? farClone : nearClone, 0, 0);
                    Graphics.ExecuteCommandBuffer(cmd);
                    cmd.Release();
                    return Read(colour, TextureFormat.RGB24).r;
                }

                // This platform cannot read an R32F texture back (Unity: "'R32_SFloat' doesn't support ReadPixels
                // usage"), so the front pass reports the depth: a depth of all zeros drops every fragment of the actor's
                // own surface (the front pass reads the texture), and the pre-pass's own depth keeps the nearer surface.
                string depths = $"{SystemInfo.graphicsDeviceType}: R32F render {ActorFadeDepth.Supported}, R32F blend "
                    + $"{SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Blend)}";
                farClone.SetTexture(ActorFadeDepth.DepthId, Texture2D.blackTexture);
                float nothingInFront = Front(depthFarFirst: false, frontIsFar: true, tested: true);
                farClone.SetTexture(ActorFadeDepth.DepthId, depth);
                Assert.That(nothingInFront, Is.LessThan(.02f), "a depth texture of zeros drops the actor's fragment: the front pass reads it (" + depths + ")");
                float free = Front(depthFarFirst: false, frontIsFar: true, tested: false);
                float behind = Front(depthFarFirst: false, frontIsFar: true, tested: true);
                float behindFarLast = Front(depthFarFirst: true, frontIsFar: true, tested: true);
                float nearer = Front(depthFarFirst: true, frontIsFar: false, tested: true);
                Assert.That(free, Is.GreaterThan(.05f), "with the depth test off the far surface draws over the near one's depth; " + depths);
                Assert.That(behind, Is.LessThan(.02f), "behind the actor's nearest surface, with the depth test on: not drawn; " + depths);
                Assert.That(behindFarLast, Is.LessThan(.02f), "and not when the far surface was drawn last into the depth: it keeps the nearer one (a min blend); " + depths);
                Assert.That(nearer, Is.GreaterThan(.05f), "the nearer surface itself is kept, whichever was drawn last into the depth; " + depths);
            }
            finally { fader.Dispose(); }
        }

        private RenderTexture Target(GraphicsFormat format)
        {
            var rt = new RenderTexture(16, 16, 0, format);
            rt.Create();
            _keep.Add(rt);
            return rt;
        }

        private Color Read(RenderTexture from, TextureFormat format)
        {
            var tex = new Texture2D(16, 16, format, false, true);
            RenderTexture.active = from;
            tex.ReadPixels(new Rect(0, 0, 16, 16), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            Color c = tex.GetPixel(8, 8);
            UnityEngine.Object.DestroyImmediate(tex);
            return c;
        }
    }
}
