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

        [Test]
        public void AFadedModelTakesADepthSlotForItsOpaquePartsAndGivesItBack()
        {
            var root = new GameObject("fade root");
            _keep.Add(root);
            var (_, _, nearR) = Quad("near", -1f, root);
            var (_, _, farR) = Quad("far", -2f, root);
            var card = Quad("card", -.5f, root);
            card.Renderer.sharedMaterial.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            var fader = new ActorFader();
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

        /// <summary>Two full quads at half alpha: drawn far to near, the front one's fragments are dropped behind the
        /// back one's only when the depth is on (the game's translucent characters write their depth as they blend).</summary>
        [Test]
        public void AFadedCharacterBlendsItsFrontSurfaceOnce()
        {
            if (!ActorFadeDepth.Supported) Assert.Ignore("R32F cannot be rendered here");
            var root = new GameObject("fade root");
            _keep.Add(root);
            var (_, nearMesh, nearR) = Quad("near", -1f, root);
            var (_, farMesh, farR) = Quad("far", -2f, root);
            var fader = new ActorFader();
            fader.Apply(root, .5f);
            var nearClone = nearR.sharedMaterial;
            var farClone = farR.sharedMaterial;
            int depthPass = nearClone.FindPass(ActorFadeDepth.PassName);
            Assert.That(depthPass, Is.GreaterThanOrEqualTo(0), "the fade clone draws the depth pass");
            var clear = new Material(Shader.Find("FFXU/ActorFadeDepthClear")) { name = "test clear" };
            _keep.Add(clear);
            clear.SetFloat("_FaderDepthClear", 1e30f);

            Color Render(float alpha, bool tested)
            {
                var depth = new RenderTexture(16, 16, 0, GraphicsFormat.R32_SFloat);
                depth.Create();
                var colour = new RenderTexture(16, 16, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                colour.Create();
                foreach (var m in new[] { nearClone, farClone })
                {
                    m.SetFloat("_ActorAlpha", alpha);
                    m.SetFloat(ActorFadeDepth.OnId, tested ? 1f : 0f);
                    m.SetTexture(ActorFadeDepth.DepthId, depth);
                }
                var cmd = new CommandBuffer();
                cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-1, 1, -1, 1, .1f, 10f));
                cmd.SetGlobalVector("_ScreenParams", new Vector4(16, 16, 1 + 1f / 16, 1 + 1f / 16));
                cmd.SetRenderTarget(depth);
                cmd.ClearRenderTarget(false, true, Color.clear);
                cmd.DrawProcedural(Matrix4x4.identity, clear, 0, MeshTopology.Triangles, 3, 1);
                cmd.DrawMesh(farMesh, Matrix4x4.identity, farClone, 0, depthPass);
                cmd.DrawMesh(nearMesh, Matrix4x4.identity, nearClone, 0, depthPass);
                cmd.SetRenderTarget(colour);
                cmd.ClearRenderTarget(false, true, Color.black);
                cmd.DrawMesh(farMesh, Matrix4x4.identity, farClone, 0, 0);
                cmd.DrawMesh(nearMesh, Matrix4x4.identity, nearClone, 0, 0);
                Graphics.ExecuteCommandBuffer(cmd);
                cmd.Release();
                var tex = new Texture2D(16, 16, TextureFormat.RGB24, false, true);
                RenderTexture.active = colour;
                tex.ReadPixels(new Rect(0, 0, 16, 16), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                Color c = tex.GetPixel(8, 8);
                Object.DestroyImmediate(tex);
                depth.Release();
                colour.Release();
                Object.DestroyImmediate(depth);
                Object.DestroyImmediate(colour);
                return c;
            }

            Color opaque = Render(1f, false), once = Render(.5f, true), twice = Render(.5f, false);
            Assert.That(opaque.r, Is.GreaterThan(.05f), "the quad is lit");
            // the far quad over black: c/2; the near one over that: c/2 + c/4
            Assert.That(twice.r, Is.EqualTo(opaque.r * .75f).Within(.02f), "without the depth both surfaces blend (the inner layers show)");
            Assert.That(once.r, Is.EqualTo(opaque.r * .5f).Within(.02f), "with the depth the front surface blends once");
            fader.Apply(root, 1f);
        }
    }
}
