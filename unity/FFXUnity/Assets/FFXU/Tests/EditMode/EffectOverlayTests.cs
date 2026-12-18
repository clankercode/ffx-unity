// FFXU (lane B552, remiem-door-emblems): a lit overlay laid exactly on a wall or door (the glowing emblems on the
// Remiem temple door) must win the depth tie with the surface under it, and nothing else may be moved.
using System.IO;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    public sealed class EffectOverlayTests
    {
        private static EffectDrawView.Look LookOf(uint flags) => EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = flags });

        /// <summary>The lit emblem card of the Remiem door: field program lmyt00-fp3, flags 0x0b (additive) and 0x109 (blended).</summary>
        [TestCase(0x0bu)]
        [TestCase(0x109u)]
        public void ALitCardLaidOnADoorIsDrawnNearer(uint flags)
        {
            var look = LookOf(flags);
            Assert.That(look.Test, Is.EqualTo(CompareFunction.LessEqual), "the card is depth-tested against the door");
            Assert.That(look.Write, Is.False, "the card writes no depth");
            Assert.That(EffectOverlay.IsOverlay(look), Is.True);
            Assert.That(EffectOverlay.ScaleFor(look), Is.EqualTo(EffectOverlay.Quanta).And.GreaterThan(0f));
            Assert.That(EffectOverlay.FloorFor(look), Is.EqualTo(EffectOverlay.Floor).And.GreaterThan(0f));
            Assert.That(EffectOverlay.MaxShareFor(look), Is.EqualTo(EffectOverlay.MaxShare).And.GreaterThan(0f), "the steps share is capped far away");
            Assert.That(EffectOverlay.PullFor(look), Is.Zero, "the shipped rule is depth steps and a world floor, not a fixed share");
        }

        /// <summary>
        /// The pull must beat what the door and the card were measured to cost, at every distance, and stay small:
        /// a twentieth of a unit (which is the larger term) up close, and from far away never more than a tenth
        /// of a percent of the distance, the cap the review asked for so the steps term (which grows with d
        /// squared) stops at the far plane instead of reaching 12.5% there.
        /// The shader's rule is a world distance of max(min(steps * d * d / (2^23 * |P[2][3]|), MaxShare * d),
        /// floor), the game camera's projection having P[2][3] = -1.0000076 (near 0.5, far 65536).
        /// </summary>
        [Test]
        public void ThePullBeatsTheNoiseOfACoplanarSurface()
        {
            const float p23 = 1.0000076f, bits = 8388608f;
            // OpenGL Core, the Remiem door from 180 units: the door rasterises up to 4 steps of the 24-bit depth
            // buffer nearer than the card's plane and the card up to 3 steps farther than its own; the worst pixel
            // of the three emblems needs 12 steps (0.053 units) to win.
            const float worstSteps = 12f, worstUnitsFar = 0.053f;
            // From 27 to 56 units the door's rasterised depth and the card's are up to 0.02 units apart, which is
            // hundreds of depth steps there (one step is 0.0001 units at 27 units).
            const float worstUnitsNear = 0.02f;
            Assert.That(EffectOverlay.Quanta, Is.GreaterThan(worstSteps), "sixteen steps against twelve");
            foreach (float distance in new[] { 8f, 16f, 32f, 64f, 128f, 256f, 512f, 1000f, 1024f, 2048f, 4096f, 5000f, 8192f, 16384f, 32768f, 65536f })
            {
                float step = distance * distance / (bits * p23);
                float pull = Mathf.Max(Mathf.Min(EffectOverlay.Quanta * step, EffectOverlay.MaxShare * distance), EffectOverlay.Floor);
                if (distance <= 56f)
                    Assert.That(pull, Is.GreaterThan(worstUnitsNear), $"the door and the card at {distance} units");
                if (distance >= 128f)
                    Assert.That(pull / distance, Is.LessThanOrEqualTo(EffectOverlay.MaxShare + 1e-9f), $"the steps share capped at a tenth of a percent of the distance at {distance} units");
                if (distance <= 128f)
                    Assert.That(pull, Is.EqualTo(EffectOverlay.Floor).Within(1e-6f), $"a twentieth of a unit up close, at {distance} units");
            }
            // The cap is what the bound at the far plane needs: uncapped, sixteen steps at 65536 units are 8192
            // units (12.5% of the distance); capped, 65.5 units (0.1%). The door case is untouched: at 180 units
            // the steps (0.062, 0.034%) are far below the cap and are not clamped.
            Assert.That(EffectOverlay.Quanta * 65536f * 65536f / (bits * p23), Is.GreaterThan(8000f), "uncapped, the far pull would be thousands of units");
            Assert.That(Mathf.Min(EffectOverlay.Quanta * 65536f * 65536f / (bits * p23), EffectOverlay.MaxShare * 65536f), Is.EqualTo(65.536f).Within(0.01f), "capped at a tenth of a percent at the far plane");
            Assert.That(EffectOverlay.Quanta * 180f * 180f / (bits * p23), Is.LessThan(EffectOverlay.MaxShare * 180f), "the cap does not bind at the door");
            Assert.That(EffectOverlay.MaxShare * 180f, Is.GreaterThan(0.17f), "the door's 0.062 units sit well under the 0.18 the cap would allow");
            float at180 = EffectOverlay.Quanta * 180f * 180f / (bits * p23);
            Assert.That(at180, Is.EqualTo(0.062f).Within(0.001f), "0.062 units at the door");
            Assert.That(at180, Is.GreaterThan(worstUnitsFar), "the steps cover the worst pixel at the owner's pose");
            // Closer than about 160 units the floor is the larger of the two, and at 27 units the steps alone are
            // a fortieth of what is needed.
            Assert.That(EffectOverlay.Quanta * 27f * 27f / (bits * p23), Is.LessThan(EffectOverlay.Floor / 10f));
            Assert.That(EffectOverlay.Quanta * 300f * 300f / (bits * p23), Is.GreaterThan(EffectOverlay.Floor));
        }

        /// <summary>A draw that writes depth is a surface of its own, and one that is not depth-tested is in no tie.</summary>
        [TestCase(0x48u, TestName = "ADrawThatWritesDepthIsNotPulled(0x48)")]
        [TestCase(0x248u, TestName = "ADrawThatWritesDepthIsNotPulled(0x248)")]
        [TestCase(0x808u, TestName = "ADrawThatIsNotDepthTestedIsNotPulled(0x808)")]
        [TestCase(0x40000000u, TestName = "ADepthClearIsNotPulled(0x40000000)")]
        [TestCase(0x10000000u, TestName = "ADepthClearIsNotPulled(0x10000000)")]
        public void OnlyAnOverlayIsPulled(uint flags)
        {
            var look = LookOf(flags);
            if ((flags & 0x800u) != 0) Assert.That(look.Test, Is.EqualTo(CompareFunction.Always), $"flags 0x{flags:x}");
            Assert.That(EffectOverlay.IsOverlay(look), Is.False, $"flags 0x{flags:x}");
            Assert.That(EffectOverlay.ScaleFor(look), Is.Zero, $"flags 0x{flags:x}");
            Assert.That(EffectOverlay.FloorFor(look), Is.Zero, $"flags 0x{flags:x}");
            Assert.That(EffectOverlay.MaxShareFor(look), Is.Zero, $"flags 0x{flags:x}");
            Assert.That(EffectOverlay.PullFor(look), Is.Zero, $"flags 0x{flags:x}");
        }

        /// <summary>What the renderer really gets: the effect shader has the pull, and the card's material switches it on.</summary>
        [Test]
        public void TheCardsMaterialCarriesThePull()
        {
            var shader = Shader.Find("FFXU/Classic/Effect");
            Assert.That(shader, Is.Not.Null, "the effect shader is in Resources");
            var material = new Material(shader);
            Assert.That(material.HasProperty("_OverlayPullScale"), Is.True, "the shader has the overlay pull");
            Assert.That(material.HasProperty("_OverlayPullFloor"), Is.True, "the shader has the overlay pull floor");
            Assert.That(material.HasProperty("_OverlayPullCap"), Is.True, "the shader has the overlay pull cap");
            EffectDrawView.ApplyMaterialState(material, LookOf(0x0bu), renderTarget: false);
            Assert.That(material.GetFloat("_OverlayPullScale"), Is.EqualTo(EffectOverlay.Quanta));
            Assert.That(material.GetFloat("_OverlayPullFloor"), Is.EqualTo(EffectOverlay.Floor));
            Assert.That(material.GetFloat("_OverlayPullCap"), Is.EqualTo(EffectOverlay.MaxShare));
            Assert.That(material.GetFloat("_OverlayPull"), Is.Zero);
            Assert.That((CompareFunction)material.GetInt("_ZTest"), Is.EqualTo(CompareFunction.LessEqual));
            EffectDrawView.ApplyMaterialState(material, LookOf(0x48u), renderTarget: false);
            Assert.That(material.GetFloat("_OverlayPullScale"), Is.Zero, "a depth-writing draw is not pulled");
            Assert.That(material.GetFloat("_OverlayPullFloor"), Is.Zero, "a depth-writing draw is not pulled");
            Assert.That(material.GetFloat("_OverlayPullCap"), Is.Zero, "a depth-writing draw is not pulled");
            Assert.That(material.GetFloat("_OverlayPull"), Is.Zero, "a depth-writing draw is not pulled");
            Object.DestroyImmediate(material);
        }

        /// <summary>
        /// The vertex stage moves an overlay's vertex along its own line to the camera by a share of its distance
        /// (so the card does not move on screen), and that share is the larger of the depth steps turned into
        /// distance (capped at a tenth of a percent of the distance, when a cap is set) and the world floor
        /// turned into distance. A pull in world units alone, or one that is not a share, or an uncapped steps
        /// term, is what this guards against: the effect shader has no other way to be asked what it does with
        /// the four numbers.
        /// </summary>
        [Test]
        public void TheShaderPullsTheVertexByAShareOfItsDistance()
        {
            string path = Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources/ClassicEffect.shader");
            string text = File.ReadAllText(path);
            Assert.That(text, Does.Match(@"float\s+p23\s*=\s*abs\(UNITY_MATRIX_P\._m23\);"));
            Assert.That(text, Does.Match(@"wp\s*\+=\s*toCam\s*\*\s*max\(\s*_OverlayPull\s*,\s*max\(\s*steps\s*,\s*_OverlayPullFloor\s*/\s*dist\s*\)\s*\);"));
            Assert.That(text, Does.Match(@"_OverlayPullScale\s*\*\s*dist\s*/\s*\(\s*8388608\.0\s*\*\s*p23\s*\)"));
            Assert.That(text, Does.Match(@"steps\s*=\s*_OverlayPullCap\s*>\s*0\s*\?\s*min\(\s*steps\s*,\s*_OverlayPullCap\s*\)\s*:\s*steps;"));
            Assert.That(text, Does.Match(@"o\.p\s*=\s*TransformWorldToHClip\(wp\);"));
            Assert.That(text, Does.Match(@"_AlphaClip,_OverlayPull,_OverlayPullScale,_OverlayPullFloor,_OverlayPullCap;"));
        }
    }
}
