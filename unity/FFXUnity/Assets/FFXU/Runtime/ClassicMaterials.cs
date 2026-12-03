// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClassicMaterials.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: fixed shaders with pass-state material properties.
#nullable enable
using System;
using System.Linq;
using FFXU.Api;
using FFXU.Gd;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    public static class ClassicMaterials
    {
        private static readonly string[] PassOrder = { "OpaqueNoMSAA", "TransparentNoMSAA", "postTransparent", "Opaque", "Transparent" };
        private static readonly float[] One = { 1, 1, 1, 1 }, Zero = { 0, 0, 0, 0 };
        private static readonly Vector4[] Directions = new Vector4[3], Colours = new Vector4[3];
        public struct State
        {
            public CullMode Cull;
            public CompareFunction Test;
            public bool Write, Blend, Post;
            public BlendMode Src, Dst;
            public BlendOp Op;
        }
        private static PassStates? MapPass(MaterialExtras extras)
        {
            if (extras.Passes == null) return null;
            foreach (var name in PassOrder)
                foreach (var pass in extras.Passes)
                    if (pass.Name == name) return pass;
            return extras.Passes.FirstOrDefault();
        }
        private static BlendMode Factor(string? name, BlendMode fallback) => name switch {
            "ZERO" => BlendMode.Zero, "ONE" => BlendMode.One,
            "SRC_ALPHA" => BlendMode.SrcAlpha, "INV_SRC_ALPHA" => BlendMode.OneMinusSrcAlpha,
            "DEST_ALPHA" => BlendMode.DstAlpha, "INV_DEST_ALPHA" => BlendMode.OneMinusDstAlpha,
            "SRC_COLOR" => BlendMode.SrcColor, "INV_SRC_COLOR" => BlendMode.OneMinusSrcColor,
            "DEST_COLOR" => BlendMode.DstColor, "INV_DEST_COLOR" => BlendMode.OneMinusDstColor,
            "SRC_ALPHA_SAT" => BlendMode.SrcAlphaSaturate, _ => fallback
        };
        public static State StateOf(MaterialExtras extras, bool forceBlend)
        {
            var pass = MapPass(extras);
            bool ccw = pass?.FrontCcw ?? false;
            bool blend = forceBlend || pass?.Blend != null;
            return new State {
                Cull = pass == null ? (extras.AlphaMode == "MASK" ? CullMode.Off : CullMode.Back) : pass.Cull switch {
                    "NONE" => CullMode.Off, "FRONT" => ccw ? CullMode.Front : CullMode.Back,
                    _ => ccw ? CullMode.Back : CullMode.Front
                },
                Test = pass?.DepthTest == false ? CompareFunction.Always : pass?.DepthFunc switch {
                    "NEVER" => CompareFunction.Never, "LESS" => CompareFunction.Less, "EQUAL" => CompareFunction.Equal,
                    "GREATER" => CompareFunction.Greater, "GREATER_EQUAL" => CompareFunction.GreaterEqual,
                    "NOT_EQUAL" => CompareFunction.NotEqual, "ALWAYS" => CompareFunction.Always, _ => CompareFunction.LessEqual
                },
                Write = pass?.DepthWrite ?? !forceBlend, Blend = blend, Post = pass?.Name == "postTransparent",
                Src = Factor(pass?.Blend?.Src, blend ? BlendMode.SrcAlpha : BlendMode.One),
                Dst = Factor(pass?.Blend?.Dst, blend ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero),
                Op = pass?.Blend?.Op switch { "REV_SUBTRACT" => BlendOp.ReverseSubtract, "SUBTRACT" => BlendOp.Subtract,
                    "MIN" => BlendOp.Min, "MAX" => BlendOp.Max, _ => BlendOp.Add }
            };
        }
        internal static bool IsWater(MaterialExtras x) => Contains(x, "water") || Contains(x, "wave");
        private static bool Contains(MaterialExtras m, string text) => m.Effect?.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        private static float Value(MaterialExtras m, string name, float fallback = 0) =>
            m.Parameters.TryGetValue(name, out var a) && a.Length > 0 ? a[0] : fallback;
        private static Vector4 Vector(float[] x) => new(x[0], x[1], x[2], x.Length > 3 ? x[3] : 1);
        private static int UV(MaterialExtras m, string name, int fallback = 0) =>
            m.Texcoords.TryGetValue(name, out var k) ? Mathf.Clamp(k, 0, 1) : fallback;
        private static Vector4 Scroll(MaterialExtras x, string name) => new(Value(x, name + "_X"), Value(x, name + "_Y"), 0, 0);
        private static void Keyword(Material m, string k, bool on) { if (on) m.EnableKeyword(k); }
        private static void ApplyState(Material m, State s)
        {
            m.SetFloat("_Cull", (int)s.Cull); m.SetFloat("_ZTest", (int)s.Test); m.SetFloat("_ZWrite", s.Write ? 1 : 0);
            m.SetFloat("_SrcBlend", (int)s.Src); m.SetFloat("_DstBlend", (int)s.Dst); m.SetFloat("_BlendOp", (int)s.Op);
        }
        public static Material Apply(MaterialExtras x, Texture2D? texture, long order, bool actor, bool layers)
        {
            bool water = IsWater(x);
            bool layer = layers || Contains(x, "prerendered");
            bool character = Contains(x, "chrlit") || actor && string.IsNullOrEmpty(x.Effect);
            string family = layer ? "Layer" : character ? "Character" : water ? "Water" : "Map";
            var shader = Resources.Load<Shader>("Classic" + family);
            if (shader == null) throw new InvalidOperationException("Missing classic shader: " + family);
            var m = new Material(shader) { name = x.Effect ?? family };
            var pass = MapPass(x);
            var s = StateOf(x, water && pass == null);
            if (layer || character) s = StateOf(new MaterialExtras(), layer);
            if (layer) s.Cull = CullMode.Off;
            bool refract = water && x.Switches.Contains("REFRACTION_ENABLED");
            if (refract)
            {
                s.Post = true; s.Blend = true; s.Src = BlendMode.One; s.Dst = BlendMode.OneMinusSrcAlpha;
                // Unity's real depth attachment occludes the post-transparent surface behind the cliffs.
                // The reference shader's R24G8 channel read is not the camera depth test here.
            }
            ApplyState(m, s);
            m.renderQueue = layer ? 2510 : s.Post ? 3800 : s.Blend
                ? 2600 + (order / 100000000L == 1 ? 0 : 500) + (int)(order % 1000) / 3 : 2000;
            if (texture != null) m.SetTexture("_Tex", texture);
            m.SetVector("_MaterialColour", Vector(x.Floats("MaterialColour", One)));
            m.SetVector("_Emissiveness", pass?.PsReads?.Contains("MaterialEmissiveness") == false ? Vector4.zero : Vector(x.Floats("MaterialEmissiveness", Zero)));
            m.SetVector("_VertexColour", Vector(x.Floats("VertexColorOrigin", One)));
            var fog = x.Floats("fgEff", One);
            m.SetFloat("_FogEffect", (fog[0] + fog[1] + fog[2]) / 3);
            m.SetFloat("_AlphaThreshold", Value(x, "AlphaThreshold"));
            m.SetVector("_Scroll", Scroll(x, "ScrollSpeed"));
            m.SetFloat("_UvMorphSet", UV(x, "TEXCOORD5", 1));
            Keyword(m, "FFX_FOG", pass?.PsReads?.Contains("fgEff") != false);
            Keyword(m, "FFX_ALPHA_TEST", character || (pass == null ? x.AlphaMode == "MASK" : !s.Blend && pass.PsReads?.Contains("AlphaThreshold") == true));
            Keyword(m, "FFX_PREMUL", s.Src == BlendMode.One && s.Dst == BlendMode.OneMinusSrcAlpha);
            Keyword(m, "FFX_UV_ANIM", Contains(x, "uvanimation"));
            Keyword(m, "FFX_UV1", UV(x, "TEXCOORD0") == 1);
            Keyword(m, "FFX_UV_MORPH", x.Switches.Contains("UV_MORPH"));
            Keyword(m, "FFX_COLOUR_MORPH", x.Switches.Contains("VERTEX_COLOR_MORPH") && x.Colors.TryGetValue("COLOR1", out int colorSet) && colorSet > 0);
            Keyword(m, "FFX_UV_SCROLL", x.Switches.Contains("UV_SCROLL"));
            Keyword(m, "FFX_TEXTURE", x.Switches.Contains("TEXTURE_ENABLED"));
            Keyword(m, "FFX_REFRACTION", refract);
            if (water)
            {
                m.SetVector("_UVSets", new Vector4(UV(x, "TEXCOORD0"), UV(x, "TEXCOORD4"), UV(x, "TEXCOORD6"), UV(x, "TEXCOORD7", 1)));
                m.SetVector("_ScrollTex0", Scroll(x, "ScrollSpeed_tex0")); m.SetVector("_ScrollTex1", Scroll(x, "ScrollSpeed_tex1"));
                m.SetVector("_ScrollN1", Scroll(x, "ScrollSpeed_nml1")); m.SetVector("_ScrollN2", Scroll(x, "ScrollSpeed_nml2"));
                m.SetVector("_SpecularColour", Vector(x.Floats("SpecularColor", new[] { .65f, .65f, .65f })));
                m.SetFloat("_Shininess", Value(x, "SpecularShininess", .59f));
                m.SetFloat("_MultiTexBlend", Value(x, "MultiTexBlendFactor", .128f));
            }
            return m;
        }
        public static void LayerPass(Material m, bool atc, int queue)
        {
            m.SetFloat("_ZWrite", atc ? 1 : 0);
            m.SetFloat("_AlphaThreshold", atc ? .5f : 0);
            m.renderQueue = queue;
        }
        public static float SetTime(Snapshot? previous, Snapshot? current, float alpha)
        {
            if (current?.Look is not { Valid: true } now) return -1;
            float t = now.GlobalTime;
            if (previous?.Look is { Valid: true } was && was.GlobalTime <= t && t - was.GlobalTime < .5f)
                t = Mathf.Lerp(was.GlobalTime, t, alpha);
            Shader.SetGlobalFloat("_ffx_time", t);
            return t;
        }
        public static void SetLook(Look? look)
        {
            if (look is not { Valid: true } l) return;
            Shader.SetGlobalVector("_ffx_colour_scale", l.ColourScale);
            Shader.SetGlobalVector("_ffx_fog_colour", l.FogColour);
            Shader.SetGlobalVector("_ffx_fog", new Vector4(l.FogNear, l.FogFar, l.FogCurve, l.FogLimit));
            Shader.SetGlobalVector("_ffx_ambient", l.Ambient + l.CharacterAmbient);
            for (int i = 0; i < 3; i++)
            {
                if (i >= l.Lights.Count) { Directions[i] = Colours[i] = Vector4.zero; continue; }
                var x = l.Lights[i];
                Directions[i] = -Gd.Space.Direction(Quaternion.AngleAxis(x.Pitch, Vector3.right) * (Quaternion.AngleAxis(x.Yaw, Vector3.up) * x.Direction.normalized));
                Colours[i] = x.Colour * x.Level;
            }
            Shader.SetGlobalVectorArray("_ffx_light_dirs", Directions);
            Shader.SetGlobalVectorArray("_ffx_light_colours", Colours);
            Shader.SetGlobalFloat("_ffx_linear_out", 0);
            Shader.SetGlobalVector("_ffx_glow", new Vector4(l.GlowNone, l.GlowFull, l.GlowGain, l.GlowSpread));
        }
    }
}
