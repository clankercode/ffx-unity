// FFXU (lane B158 review): the face shadow fix is a receiver-side bias on the characters' key light only. These pin
// it in the shader source (as AmbientOcclusionTests does): the key shadow samples an offset point and fades at grazing
// angles, the map (ground) shadow still samples the surface itself, and only the character path asks for the key.
#nullable enable
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class CharKeyShadowBiasTests
    {
        private static string Read(params string[] parts)
        {
            var all = new string[parts.Length + 2];
            all[0] = Application.dataPath;
            all[1] = "FFXU";
            Array.Copy(parts, 0, all, 2, parts.Length);
            return File.ReadAllText(Path.Combine(all));
        }

        /// <summary>The body of the first <paramref name="signature"/> after <paramref name="from"/>, up to its closing brace.</summary>
        private static string Body(string text, string signature, int from)
        {
            int start = text.IndexOf(signature, from, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), signature + " must exist");
            int open = text.IndexOf('{', start), depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0) return text.Substring(open, i - open + 1);
            }
            Assert.Fail(signature + " has no closing brace");
            return "";
        }

        [Test]
        public void KeyShadowSamplesAnOffsetPointAndFadesAtGrazingAngles()
        {
            string text = Read("Runtime", "Look", "Shadows", "Shadows.hlsl");
            int real = text.IndexOf("#elif FFXU_SHADOWS", StringComparison.Ordinal);
            Assert.That(real, Is.GreaterThanOrEqualTo(0));
            string key = Body(text, "float FfxuKeyShadow(float3 world, float3 normal)", real);
            // Sampling the surface itself under B114's tight caster bias (0.14) gave Seymour's close face diagonal acne.
            Assert.That(key, Does.Not.Contain("FfxuShadow(world)"), "the key shadow must not sample the surface point");
            Assert.That(key, Does.Contain("FfxuShadow(biased)"));
            Assert.That(key, Does.Contain("slope"), "the normal offset grows with the slope to the light");
            Assert.That(key, Does.Contain("smoothstep("), "faces turned from the light fade out instead of striping");
        }

        [Test]
        public void GroundShadowStillSamplesTheSurfaceItself()
        {
            string text = Read("Runtime", "Look", "Shadows", "Shadows.hlsl");
            int real = text.IndexOf("#elif FFXU_SHADOWS", StringComparison.Ordinal);
            string map = Body(text, "float3 FfxuMapShadow(float3 baked, float3 world, float3 normal)", real);
            // Contact shadows under feet stay attached: the map receiver is not offset.
            Assert.That(map, Does.Contain("FfxuShadow(world)"));
            Assert.That(map, Does.Not.Contain("biased"));
        }

        [Test]
        public void OnlyTheCharacterPathAsksForTheKeyShadow()
        {
            string text = Read("Runtime", "Shaders", "ClassicSurface.hlsl");
            int call = text.IndexOf("FfxuKeyShadow(", StringComparison.Ordinal);
            Assert.That(call, Is.GreaterThanOrEqualTo(0));
            Assert.That(text.IndexOf("FfxuKeyShadow(", call + 1, StringComparison.Ordinal), Is.EqualTo(-1), "one caller");
            int character = text.LastIndexOf("#if FFX_CHARACTER", call, StringComparison.Ordinal);
            Assert.That(character, Is.GreaterThanOrEqualTo(0));
            string between = text.Substring(character, call - character);
            Assert.That(between, Does.Not.Contain("#endif").And.Not.Contain("#else"), "the call sits inside FFX_CHARACTER");
            Assert.That(text.Substring(call, 60), Does.Contain("FfxuKeyShadow(i.world, n)"), "the call passes the normal");
        }

        [Test]
        public void CharacterClothKeepsItsOwnBlendUnlessDisplacementIsAsked()
        {
            // B158's displacement mode is selected only by _ClothBase.z (set by ClothView.BindDisplacement for swapped
            // high-detail actors); every other cloth keeps the game's blend toward the simulated point.
            string text = Read("Runtime", "Shaders", "ClassicSurface.hlsl");
            int mode = text.IndexOf("if (_ClothBase.z > .5)", StringComparison.Ordinal);
            Assert.That(mode, Is.GreaterThanOrEqualTo(0));
            int other = text.IndexOf("} else {", mode, StringComparison.Ordinal);
            string game = text.Substring(other, text.IndexOf('}', other + 8) - other);
            Assert.That(game, Does.Contain("o.world=lerp(o.world,c.xyz,o.cloth.x)"));
        }
    }
}
