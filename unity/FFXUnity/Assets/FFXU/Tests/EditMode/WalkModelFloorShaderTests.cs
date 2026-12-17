// FFXU (lane B514, walk-model-yuna): the invisible floor of a painted 2D room hides what goes below it (owner report
// 1617_hiku02: the wedding dress's train showed through the painted floor). These pin the two shader halves in the
// source, as CharKeyShadowBiasTests does: the floor draws its eye depth in a pass of its own (no scene depth: water and
// floor effects keep Classic's), and characters and cloth skip fragments under it, except their shadow and pick passes.
#nullable enable
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class WalkModelFloorShaderTests
    {
        private static string Read(params string[] parts)
        {
            var all = new string[parts.Length + 2];
            all[0] = Application.dataPath;
            all[1] = "FFXU";
            Array.Copy(parts, 0, all, 2, parts.Length);
            return File.ReadAllText(Path.Combine(all));
        }

        [Test]
        public void TheRoomFloorHasAnUnderFloorDepthPassAndStillNoSceneDepth()
        {
            string text = Read("Runtime", "Rooms3D", "Resources", "FfxuRoomFloor.shader");
            int pass = text.IndexOf("Name \"UnderFloorDepth\"", StringComparison.Ordinal);
            Assert.That(pass, Is.GreaterThan(0), "the floor's private depth pass");
            string body = text.Substring(pass);
            StringAssert.Contains("\"LightMode\"=\"FFXU_UnderFloorDepth\"", body, "a tag no pipeline list draws");
            StringAssert.Contains("BlendOp Min", body, "the nearest floor surface per pixel");
            StringAssert.Contains("ZWrite Off", body, "never the scene's depth");
            StringAssert.DoesNotContain("\"LightMode\"=\"DepthOnly\"", text, "B149/B352: the floor writes no scene depth");
            StringAssert.DoesNotContain("\"LightMode\"=\"UniversalForward\"", text);
        }

        [Test]
        public void CharactersAndClothSkipFragmentsUnderTheFloor()
        {
            string text = Read("Runtime", "Shaders", "ClassicSurface.hlsl");
            StringAssert.Contains("TEXTURE2D(_FfxuUnderFloor)", text);
            int use = text.IndexOf("_FfxuUnderFloorOn > .5", StringComparison.Ordinal);
            Assert.That(use, Is.GreaterThan(0), "the frag tests the floor only while a 2D room draws it");
            // the guard right before the test: characters and cloth, never their shadow caster or target-pick pass
            int guard = text.LastIndexOf("#if", use, StringComparison.Ordinal);
            string line = text.Substring(guard, text.IndexOf('\n', guard) - guard);
            StringAssert.Contains("FFX_CHARACTER", line);
            StringAssert.Contains("FFX_CLOTH", line);
            StringAssert.Contains("!FFXU_SHADOW_CASTER", line);
            StringAssert.Contains("!FFXU_TARGET_ID", line);
            // a height test, so feet standing on the floor are kept
            int end = text.IndexOf("#endif", use, StringComparison.Ordinal);
            StringAssert.Contains("floorY - i.world.y", text.Substring(use, end - use));
        }
    }
}
