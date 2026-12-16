// FFXU (lane B331, light-flicker-1x): EditMode tests for the flickering-light AlwaysAtOne rule and zero-alloc guarantee.
using System;
using System.IO;
using System.Text;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class FlickerLightRuleTests
    {
        [TearDown]
        public void Reset() => AlwaysAtOne.Forced = null;

        private struct SyntheticDraw
        {
            public ulong Key;
            public uint Flags; // 0xA = additive textured, 0x8 = alpha textured, 0x2 = additive untextured
            public string Texture;
            public int Pass;
            public Vector3 Center;
            public float Width;
            public float Height;
            public Color Colour;
            public float UvOffset;
        }

        private static byte[] MakeWire(uint update, params SyntheticDraw[] draws)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(0x52445846u); // "FXDR"
            w.Write((ushort)5);
            w.Write((ushort)0);
            w.Write(update);
            w.Write(0u);
            w.Write(0u);
            w.Write((uint)draws.Length);
            for (int d = 0; d < draws.Length; d++)
            {
                var sd = draws[d];
                byte[] tex = Encoding.ASCII.GetBytes(sd.Texture ?? "");
                w.Write(0u);
                w.Write((uint)sd.Key);
                w.Write((uint)(sd.Key >> 32));
                w.Write(0u);
                w.Write(sd.Flags);
                w.Write((ushort)0);
                w.Write((byte)0);
                w.Write((byte)sd.Pass);
                w.Write((byte)0); // technique
                w.Write((byte)0); // blends
                w.Write((byte)0); // sampler
                w.Write(new byte[48]);
                w.Write((ushort)tex.Length);
                if (tex.Length > 0) w.Write(tex);
                w.Write(4u); // 4 vertices (1 quad)
                w.Write(6u); // 6 indices
                float hw = sd.Width * 0.5f;
                float hh = sd.Height * 0.5f;
                // Note: Frame.Decode mirrors X (-x); synthetic positions are symmetric around Center.
                Vector3[] p =
                {
                    new Vector3(sd.Center.x - hw, sd.Center.y - hh, sd.Center.z),
                    new Vector3(sd.Center.x + hw, sd.Center.y - hh, sd.Center.z),
                    new Vector3(sd.Center.x + hw, sd.Center.y + hh, sd.Center.z),
                    new Vector3(sd.Center.x - hw, sd.Center.y + hh, sd.Center.z),
                };
                for (int v = 0; v < 4; v++) { w.Write(p[v].x); w.Write(p[v].y); w.Write(p[v].z); }
                for (int v = 0; v < 4; v++) { w.Write(sd.Colour.r); w.Write(sd.Colour.g); w.Write(sd.Colour.b); w.Write(sd.Colour.a); }
                w.Write(0f + sd.UvOffset); w.Write(0f);
                w.Write(1f + sd.UvOffset); w.Write(0f);
                w.Write(1f + sd.UvOffset); w.Write(1f);
                w.Write(0f + sd.UvOffset); w.Write(1f);
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)2);
                w.Write((ushort)0); w.Write((ushort)2); w.Write((ushort)3);
            }
            w.Write(0u); w.Write(0f); w.Write(0u); w.Write(0u);
            return ms.ToArray();
        }

        private static uint FieldOwner(uint fpIndex) => (1u << 24) | fpIndex;
        private static uint MagicOwner(uint magicId) => (2u << 24) | magicId;

        [Test]
        public void FlickeringLightFieldProgramIsPickedByEffectDrawViewAtOne()
        {
            // Simulates mtgz07-fp7 (NOT on the hand list): stationary additive glow whose brightness loops sinusoidally.
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            uint[] owners = { FieldOwner(7) };
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    var wire = MakeWire(u, new SyntheticDraw
                    {
                        Key = 0x1001ul,
                        Flags = 0xA, // additive textured
                        Texture = "glow_crystal",
                        Center = new Vector3(182f, 51f, 288f),
                        Width = 12f,
                        Height = 16f,
                        Colour = new Color(0.4f * pulse, 0.3f * pulse, 0.8f * pulse, 0.5f),
                    });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/mtgz/mtgz07/", owners, u, tex);
                }
                Assert.That(AlwaysAtOne.Effect("mtgz07-fp7"), Is.False, "must not rely on a hand-list entry for mtgz07");
                Assert.That(view.IsAtOneForCensus("mtgz07-fp7"), Is.True, "rule must pick stationary looping additive light flicker");
                var (draws, _) = view.AtOneShown();
                Assert.That(draws, Is.GreaterThan(0), "AlwaysAtOne pipeline must own and draw the classified flickering light");

                // Unowned boundary frame (e.g. ppp object expired right before fxowner snapshot): Build must still skip it.
                Assert.That(view.AtOneSkipsForTest(null, 0x1001ul), Is.True, "unowned draw of a classified flickering light key must stay owned by AtOne (no double-draw flash)");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void MovingEffectIsNotPicked()
        {
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            uint[] owners = { FieldOwner(0) };
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    var wire = MakeWire(u, new SyntheticDraw
                    {
                        Key = 0x2001ul,
                        Flags = 0xA,
                        Texture = "pyrefly",
                        Center = new Vector3(10f + (u - 100) * 3.0f, 5f, 20f), // moving across room
                        Width = 4f,
                        Height = 4f,
                        Colour = new Color(0.8f * pulse, 0.7f * pulse, 0.2f * pulse, 0.5f),
                    });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/mtgz/mtgz07/", owners, u, tex);
                }
                Assert.That(view.IsAtOneForCensus("mtgz07-fp0"), Is.False, "moving effect must stay at game speed");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void StoryEffectsBattleSpellAndOneWayFadeAreNotPicked()
        {
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            uint[] owners = { MagicOwner(0x01e1), FieldOwner(12) };
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    float fade = Mathf.Clamp01((u - 100) / 39f); // monotonic one-way story fade-in
                    var wire = MakeWire(u,
                        new SyntheticDraw
                        {
                            Key = 0x3001ul,
                            Flags = 0xA,
                            Texture = "spell_glow",
                            Center = new Vector3(0f, 10f, 0f),
                            Width = 8f,
                            Height = 8f,
                            Colour = new Color(pulse, pulse, pulse, 0.5f),
                        },
                        new SyntheticDraw
                        {
                            Key = 0x3002ul,
                            Flags = 0xA,
                            Texture = "story_fade",
                            Center = new Vector3(20f, 10f, 0f),
                            Width = 10f,
                            Height = 10f,
                            Colour = new Color(fade, fade, fade, 0.5f),
                        });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/test/test01/", owners, u, tex);
                }
                Assert.That(view.IsAtOneForCensus("magic-01e1"), Is.False, "battle spell must stay at game speed");
                Assert.That(view.IsAtOneForCensus("test01-fp12"), Is.False, "monotonic story fade must stay at game speed");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void ScriptOrActorPlacedMatrixEffectIsNotPicked()
        {
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            // fp0 = PlacedByMatrix 0x100 (script-placed / save sphere), fp1 = stuck to actor (0x01)
            uint[] owners = { FieldOwner(0), FieldOwner(1) };
            uint[] flags = { 0x100u, 0x001u };
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    var wire = MakeWire(u,
                        new SyntheticDraw
                        {
                            Key = 0x3101ul,
                            Flags = 0xA,
                            Texture = "save_sphere",
                            Center = new Vector3(10f, 5f, 10f),
                            Width = 8f,
                            Height = 8f,
                            Colour = new Color(0.2f * pulse, 0.5f * pulse, 0.9f * pulse, 0.5f),
                        },
                        new SyntheticDraw
                        {
                            Key = 0x3102ul,
                            Flags = 0xA,
                            Texture = "npc_glow",
                            Center = new Vector3(20f, 5f, 10f),
                            Width = 6f,
                            Height = 6f,
                            Colour = new Color(0.7f * pulse, 0.7f * pulse, 0.3f * pulse, 0.5f),
                        });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/mtgz/mtgz06/", owners, u, tex, flags);
                }
                Assert.That(view.IsAtOneForCensus("mtgz06-fp0"), Is.False, "script-placed matrix effect must stay at game speed");
                Assert.That(view.IsAtOneForCensus("mtgz06-fp1"), Is.False, "actor-attached effect must stay at game speed");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void WaterEffectsFlatSheetAlphaAndScrollingConstantBrightnessAreNotPicked()
        {
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            uint[] owners = { FieldOwner(5), FieldOwner(6), FieldOwner(7) };
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    float expand = 4f + (u - 100) * 0.6f; // expanding water ripple
                    var wire = MakeWire(u,
                        // fp5: room-wide flat horizontal water surface sheet (height = 0, huge width)
                        new SyntheticDraw
                        {
                            Key = 0x4001ul,
                            Flags = 0xA,
                            Texture = "water_sheet",
                            Center = new Vector3(100f, 0f, 100f),
                            Width = 320f,
                            Height = 0f,
                            Colour = new Color(0.2f * pulse, 0.5f * pulse, 0.6f * pulse, 0.4f),
                            UvOffset = (u - 100) * 0.05f,
                        },
                        // fp6: alpha-blended water/splash (not additive)
                        new SyntheticDraw
                        {
                            Key = 0x4002ul,
                            Flags = 0x8, // alpha blended, NOT additive
                            Texture = "water_splash",
                            Center = new Vector3(50f, 5f, 50f),
                            Width = 10f,
                            Height = 10f,
                            Colour = new Color(0.3f * pulse, 0.5f * pulse, 0.6f * pulse, 0.4f),
                        },
                        // fp7: expanding ripple / constant-brightness scrolling water
                        new SyntheticDraw
                        {
                            Key = 0x4003ul,
                            Flags = 0xA,
                            Texture = "water_ripple",
                            Center = new Vector3(30f, 2f, 30f),
                            Width = expand,
                            Height = 2f,
                            Colour = new Color(0.3f, 0.5f, 0.6f, 0.4f),
                            UvOffset = (u - 100) * 0.08f,
                        });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/mtgz/mtgz07/", owners, u, tex);
                }
                Assert.That(view.IsAtOneForCensus("mtgz07-fp5"), Is.False, "flat horizontal water sheet must not be picked");
                Assert.That(view.IsAtOneForCensus("mtgz07-fp6"), Is.False, "alpha-blended water must not be picked");
                Assert.That(view.IsAtOneForCensus("mtgz07-fp7"), Is.False, "expanding/constant water must not be picked");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void SkyScaleNoiseAndTablePlacedSaveSphereAreNotPicked()
        {
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            // fp35: table-placed save sphere (1 opaque shell + 1 weak additive sparkle, effCv < 0.02); fp9: sky-scale 5000u draw
            uint[] owners = { FieldOwner(35), FieldOwner(35), FieldOwner(9) };
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    var wire = MakeWire(u,
                        new SyntheticDraw
                        {
                            Key = 0x4501ul,
                            Flags = 0x8, // opaque/alpha shell dominating brightness
                            Texture = "sphere_body",
                            Center = new Vector3(10f, 5f, 10f),
                            Width = 8f,
                            Height = 8f,
                            Colour = new Color(0.9f, 0.9f, 0.9f, 1.0f),
                        },
                        new SyntheticDraw
                        {
                            Key = 0x4502ul,
                            Flags = 0xA, // faint additive sparkle (50% of draws, <2% total brightness swing)
                            Texture = "sphere_glow",
                            Center = new Vector3(10f, 5f, 10f),
                            Width = 8f,
                            Height = 8f,
                            Colour = new Color(0.04f * pulse, 0.04f * pulse, 0.04f * pulse, 0.5f),
                        },
                        new SyntheticDraw
                        {
                            Key = 0x4503ul,
                            Flags = 0xA, // huge 5000u sky-scale / garbage draw
                            Texture = "sky_noise",
                            Center = new Vector3(0f, 0f, 0f),
                            Width = 5000f,
                            Height = 3000f,
                            Colour = new Color(0.5f * pulse, 0.5f * pulse, 0.5f * pulse, 0.5f),
                        });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/kino/kino04/", owners, u, tex);
                }
                Assert.That(view.IsAtOneForCensus("kino04-fp35"), Is.False, "table-placed save sphere with steady shell must stay at game speed");
                Assert.That(view.IsAtOneForCensus("kino04-fp9"), Is.False, "sky-scale far draw must stay at game speed");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void SettingOffPutsEverythingBackAtGameSpeed()
        {
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            uint[] owners = { FieldOwner(7) };
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    var wire = MakeWire(u, new SyntheticDraw
                    {
                        Key = 0x5001ul,
                        Flags = 0xA,
                        Texture = "glow",
                        Center = new Vector3(10f, 10f, 10f),
                        Width = 8f,
                        Height = 10f,
                        Colour = new Color(0.5f * pulse, 0.5f * pulse, 0.8f * pulse, 0.5f),
                    });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/mtgz/mtgz07/", owners, u, tex);
                }
                Assert.That(view.IsAtOneForCensus("mtgz07-fp7"), Is.True, "picked while setting is on");

                // Setting turned off: AlwaysAtOne.On becomes false and AtOne deactivates -> back to game speed.
                AlwaysAtOne.Forced = false;
                Assert.That(AlwaysAtOne.On, Is.False);
                Assert.That(view.AtOneActiveForTest(4.0), Is.False, "setting off must deactivate AlwaysAtOne even at 4x");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void ClassifierAllocatesZeroBytesPerCaptureAfterWarmup()
        {
            Assert.That(AllocCounter.Available, Is.True, "AllocCounter must be available in EditMode");
            var clf = new FlickerLightClassifier();
            var frame = new EffectDrawView.Frame();
            string[] ids = { "mtgz07-fp7", "mtgz07-fp8", "mtgz07-fp0", "magic-01e1" };
            Func<int, string> idOf = i => ids[i % ids.Length];

            byte[] wire = MakeWire(100,
                new SyntheticDraw { Key = 1, Flags = 0xA, Texture = "a", Center = new Vector3(1, 2, 3), Width = 6, Height = 8, Colour = new Color(0.5f, 0.4f, 0.7f, 0.5f) },
                new SyntheticDraw { Key = 2, Flags = 0xA, Texture = "b", Center = new Vector3(4, 2, 3), Width = 6, Height = 8, Colour = new Color(0.3f, 0.4f, 0.7f, 0.5f) },
                new SyntheticDraw { Key = 3, Flags = 0xA, Texture = "c", Center = new Vector3(8, 2, 3), Width = 4, Height = 4, Colour = new Color(0.2f, 0.4f, 0.5f, 0.5f) },
                new SyntheticDraw { Key = 4, Flags = 0xA, Texture = "d", Center = new Vector3(0, 2, 3), Width = 4, Height = 4, Colour = new Color(0.8f, 0.4f, 0.2f, 0.5f) });
            Assert.That(frame.Decode(wire, wire.Length), Is.True);

            // Warm up slots and JIT.
            for (int k = 0; k < 25; k++) clf.Observe(frame, idOf);

            long best = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int k = 0; k < 60; k++) clf.Observe(frame, idOf);
                return AllocCounter.Since(before);
            });
            Assert.That(best, Is.EqualTo(0), "FlickerLightClassifier.Observe must allocate 0 bytes per capture");
        }

        [Test]
        public void FrameBufferRefractionEffectIsNotPicked()
        {
            // Mimics znkd03-fp52/fp69: a field program mixing FrameBuffer distortion/heat-haze with an oscillating
            // additive glow. AtOneDraw skips FrameBuffer draws, so classifying it would delete the refraction at >1x.
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            uint[] owners = { FieldOwner(52), FieldOwner(52) };
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    var wire = MakeWire(u,
                        new SyntheticDraw
                        {
                            Key = 0x6001ul,
                            Flags = 0x8,
                            Texture = EffectDrawView.FrameBufferName,
                            Center = new Vector3(10f, 5f, 10f),
                            Width = 14f,
                            Height = 14f,
                            Colour = new Color(0.5f, 0.5f, 0.5f, 0.5f),
                        },
                        new SyntheticDraw
                        {
                            Key = 0x6002ul,
                            Flags = 0xA,
                            Texture = "heat_glow",
                            Center = new Vector3(10f, 5f, 10f),
                            Width = 10f,
                            Height = 10f,
                            Colour = new Color(0.6f * pulse, 0.4f * pulse, 0.2f * pulse, 0.5f),
                        });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/znkd/znkd03/", owners, u, tex);
                }
                Assert.That(view.IsAtOneForCensus("znkd03-fp52"), Is.False, "field program with FrameBuffer draw must never be put at 1x");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void FlatHorizontalWaterRippleExcludedWhileStaticTableLightPoolIsPicked()
        {
            // fp1 mimics ptkl10 dock water rings (flat y=0, xz=14, scrolling UVs + pulsing alpha): must stay at game speed.
            // fp7 mimics bsvr03 lantern light pool on a table (flat y=0, xz=12, static UVs, zero drift): must be picked.
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            uint[] owners = { FieldOwner(1), FieldOwner(7) };
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    var wire = MakeWire(u,
                        new SyntheticDraw
                        {
                            Key = 0x6101ul,
                            Flags = 0xA,
                            Texture = "dock_ripple",
                            Center = new Vector3(20f, 0f, 20f),
                            Width = 14f,
                            Height = 0f, // flat horizontal
                            Colour = new Color(0.5f * pulse, 0.5f * pulse, 0.6f * pulse, 0.5f),
                            UvOffset = (u - 100) * 0.04f, // scrolling water UVs
                        },
                        new SyntheticDraw
                        {
                            Key = 0x6102ul,
                            Flags = 0xA,
                            Texture = "table_pool",
                            Center = new Vector3(50f, 0f, 20f),
                            Width = 12f,
                            Height = 0f, // flat horizontal
                            Colour = new Color(0.8f * pulse, 0.6f * pulse, 0.3f * pulse, 0.5f),
                            UvOffset = 0f, // completely static UVs and position
                        });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/ptkl/ptkl10/", owners, u, tex);
                }
                Assert.That(view.IsAtOneForCensus("ptkl10-fp1"), Is.False, "flat horizontal UV-scrolling water ripple must stay at game speed");
                Assert.That(view.IsAtOneForCensus("ptkl10-fp7"), Is.True, "stationary static-UV horizontal lantern light pool must still be picked");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void SubtleBreathingMonotonicSettleZeroSizeAndFarCoordAreNotPicked()
        {
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            uint[] owners = { FieldOwner(10), FieldOwner(11), FieldOwner(12), FieldOwner(13) };
            try
            {
                for (uint u = 100; u < 150; u++)
                {
                    int k = (int)(u - 100);
                    float subtle = 0.5f + 0.025f * Mathf.Sin(k * 0.5f); // CV ~ 0.035 (< 0.06)
                    float fadeWithWiggle = k < 20 ? 0.1f + 0.7f * (k / 20f) : 0.8f + ((k & 1) == 0 ? 0.015f : -0.015f);
                    float pulse = 0.5f + 0.35f * Mathf.Sin(k * 0.5f);
                    var wire = MakeWire(u,
                        new SyntheticDraw // fp10: subtle 3.5% breathing glow
                        {
                            Key = 0x6201ul,
                            Flags = 0xA,
                            Texture = "subtle_glow",
                            Center = new Vector3(10f, 5f, 10f),
                            Width = 10f,
                            Height = 10f,
                            Colour = new Color(subtle, subtle, subtle, 0.5f),
                        },
                        new SyntheticDraw // fp11: monotonic fade-in with 2% settle jitter
                        {
                            Key = 0x6202ul,
                            Flags = 0xA,
                            Texture = "fade_wiggle",
                            Center = new Vector3(30f, 5f, 10f),
                            Width = 10f,
                            Height = 10f,
                            Colour = new Color(fadeWithWiggle, fadeWithWiggle, fadeWithWiggle, 0.5f),
                        },
                        new SyntheticDraw // fp12: zero-size degenerate/culled quad
                        {
                            Key = 0x6203ul,
                            Flags = 0xA,
                            Texture = "zero_quad",
                            Center = new Vector3(50f, 5f, 10f),
                            Width = 0f,
                            Height = 0f,
                            Colour = new Color(pulse, pulse, pulse, 0.5f),
                        },
                        new SyntheticDraw // fp13: far-coordinate garbage draw
                        {
                            Key = 0x6204ul,
                            Flags = 0xA,
                            Texture = "far_coord",
                            Center = new Vector3(520000f, 5f, 10f),
                            Width = 10f,
                            Height = 10f,
                            Colour = new Color(pulse, pulse, pulse, 0.5f),
                        });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/guad/guad06/", owners, u, tex);
                }
                Assert.That(view.IsAtOneForCensus("guad06-fp10"), Is.False, "subtle ~3.5% breathing glow must not be picked");
                Assert.That(view.IsAtOneForCensus("guad06-fp11"), Is.False, "monotonic fade with tiny settle jitter must not be picked");
                Assert.That(view.IsAtOneForCensus("guad06-fp12"), Is.False, "zero-size degenerate quad must not be picked");
                Assert.That(view.IsAtOneForCensus("guad06-fp13"), Is.False, "far-coordinate garbage draw must not be picked");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private sealed class SkipFirstDrawFilter : FFXU.Runtime.Effects.Remaster.EffectDrawFilter
        {
            public int CapturedCount { get; private set; }
            public override void Capture(EffectDrawView.Frame frame, Func<int, string> idOf, string level) => CapturedCount++;
            public override bool SkipsDraw(int draw) => draw == 0;
            public override bool IsDrawSkipped(int draw) => draw == 0;
        }

        [Test]
        public void PerDrawReplacementFilterPreventsAtOneDoubleDraw()
        {
            // A draw hidden by a per-draw replacement filter (such as FieldPyreflies) must not be copied into AtOne,
            // even when its parent field program is classified as a flickering light.
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            var filter = new SkipFirstDrawFilter();
            uint[] owners = { FieldOwner(7), FieldOwner(7) };
            FFXU.Runtime.Effects.Remaster.EffectReplacements.RegisterDrawFilter(filter, "test-pyrefly-filter");
            try
            {
                for (uint u = 100; u < 140; u++)
                {
                    float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                    var wire = MakeWire(u,
                        new SyntheticDraw // draw 0: replaced by per-draw filter
                        {
                            Key = 0x6301ul,
                            Flags = 0xA,
                            Texture = "pyrefly_card",
                            Center = new Vector3(10f, 5f, 10f),
                            Width = 6f,
                            Height = 6f,
                            Colour = new Color(0.7f * pulse, 0.7f * pulse, 0.9f * pulse, 0.5f),
                        },
                        new SyntheticDraw // draw 1: ordinary light glow of same program
                        {
                            Key = 0x6302ul,
                            Flags = 0xA,
                            Texture = "lamp_glow",
                            Center = new Vector3(10f, 5f, 10f),
                            Width = 10f,
                            Height = 10f,
                            Colour = new Color(0.7f * pulse, 0.5f * pulse, 0.2f * pulse, 0.5f),
                        });
                    Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                    view.AtOneTakeForTest("/map/mtgz/mtgz07/", owners, u, tex);
                }
                Assert.That(view.IsAtOneForCensus("mtgz07-fp7"), Is.True, "parent field program still qualifies");
                Assert.That(filter.CapturedCount, Is.GreaterThan(0), "draw filter must have seen captures before AtOneTake");
                var (draws, _) = view.AtOneShown();
                Assert.That(draws, Is.EqualTo(1), "only the non-replaced draw may be kept in AtOne (no double-draw of replaced pyrefly card)");
            }
            finally
            {
                FFXU.Runtime.Effects.Remaster.EffectReplacements.UnregisterDrawFilter(filter);
                filter.Dispose();
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void AtOneGpuBlendSkipsRedundantUploadsAndAllocatesZeroBytes()
        {
            Assert.That(AllocCounter.Available, Is.True, "AllocCounter must be available in EditMode");
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            uint[] owners = { FieldOwner(0) }; // bsyt03-fp0 (hand-listed, active from state 0)
            try
            {
                var w1 = MakeWire(100, new SyntheticDraw
                {
                    Key = 0x7001ul, Flags = 0xA, Texture = "lamp",
                    Center = new Vector3(10f, 5f, 10f), Width = 6f, Height = 6f,
                    Colour = new Color(0.2f, 0.2f, 0.2f, 0.5f),
                });
                var w2 = MakeWire(101, new SyntheticDraw
                {
                    Key = 0x7001ul, Flags = 0xA, Texture = "lamp",
                    Center = new Vector3(10f, 5f, 10f), Width = 6f, Height = 6f,
                    Colour = new Color(0.8f, 0.8f, 0.8f, 0.5f),
                });
                Assert.That(view.Capture.Decode(w1, w1.Length), Is.True);
                view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 100.0, tex);
                Assert.That(view.Capture.Decode(w2, w2.Length), Is.True);
                view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 101.0, tex);

                // First draw in bracket [100, 101] uploads once.
                view.AtOneDrawGpuAtForTest(100.25);
                int uploadsAfterFirst = view.AtOneMeshUploadsForTest;
                var (_, sum25) = view.AtOneShown();

                // Advancing 60 sub-frames inside [100, 101] must upload 0 more times and allocate 0 bytes.
                long best = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int k = 1; k <= 60; k++)
                        view.AtOneDrawGpuAtForTest(100.0 + k / 61.0);
                    return AllocCounter.Since(before);
                });
                Assert.That(view.AtOneMeshUploadsForTest, Is.EqualTo(uploadsAfterFirst), "sub-frames within a 30 Hz bracket must reuse uploaded _atMesh via GPU blend");
                Assert.That(best, Is.EqualTo(0), "steady-frame AtOne GPU blend update must allocate 0 bytes");

                view.AtOneDrawGpuAtForTest(100.75);
                Assert.That(view.AtOneBlendWeightForTest, Is.EqualTo(0.75f).Within(1e-4f));
                var (_, sum75) = view.AtOneShown();
                Assert.That(sum75, Is.GreaterThan(sum25), "AtOneShown must reflect GPU-blended brightness across the bracket");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void SettledAndDisqualifiedEffectsStopScanningVertices()
        {
            var clf = new FlickerLightClassifier();
            var frame = new EffectDrawView.Frame();
            string[] ids = { "ptkl10-fp1", "ptkl10-fp35" };
            Func<int, string> idOf = i => ids[i % ids.Length];

            // fp1 = flat horizontal UV-scrolling water ripple (disqualified after MinSamples);
            // fp35 = stationary flickering torch (classified as flickering).
            for (uint u = 100; u < 140; u++)
            {
                float pulse = 0.5f + 0.35f * Mathf.Sin((u - 100) * 0.5f);
                byte[] wire = MakeWire(u,
                    new SyntheticDraw
                    {
                        Key = 0x8001ul, Flags = 0xA, Texture = "ripple",
                        Center = new Vector3(10f, 0f, 10f), Width = 14f, Height = 0f,
                        Colour = new Color(0.5f * pulse, 0.5f * pulse, 0.6f * pulse, 0.5f),
                        UvOffset = (u - 100) * 0.05f,
                    },
                    new SyntheticDraw
                    {
                        Key = 0x8002ul, Flags = 0xA, Texture = "torch",
                        Center = new Vector3(30f, 5f, 10f), Width = 6f, Height = 8f,
                        Colour = new Color(0.8f * pulse, 0.5f * pulse, 0.2f * pulse, 0.5f),
                    });
                Assert.That(frame.Decode(wire, wire.Length), Is.True);
                clf.Observe(frame, idOf);
            }
            Assert.That(clf.IsFlickering("ptkl10-fp1"), Is.False, "water ripple must stay disqualified");
            Assert.That(clf.IsFlickering("ptkl10-fp35"), Is.True, "torch must be classified as flickering");
            Assert.That(clf.LastObservedVertices, Is.EqualTo(0), "once effects are classified or disqualified, steady-state Observe must scan 0 vertices");
        }

        [Test]
        public void MixedFlatFlaresAnd3DGlowPlusDancingTorchStayPicked()
        {
            var clf = new FlickerLightClassifier();
            var frame = new EffectDrawView.Frame();
            // First 3 draws belong to mtgz07-fp3 (2 drifting flat horizontal flares + 1 slow-pulsing 3D mushroom glow);
            // 4th draw belongs to ptkl10-fp43 (compact dancing torch flame on Path 2 with ~1.2u per-frame wobble, <=0.7u drift).
            string[] ids = { "mtgz07-fp3", "mtgz07-fp3", "mtgz07-fp3", "ptkl10-fp43" };
            Func<int, string> idOf = i => ids[i % ids.Length];

            for (uint u = 100; u < 160; u++)
            {
                float t = u - 100;
                // Slow mushroom glow (period ~35 ticks -> 2 reversals happen after sample 10, so early flat-ripple
                // disqualification must NOT kill a mixed 3D+flat light program).
                float slowPulse = 0.6f + 0.3f * Mathf.Sin(t * 0.22f);
                float fastPulse = 0.6f + 0.3f * Mathf.Sin(t * 0.7f);
                float wobble = ((u & 1) == 0 ? 0.6f : -0.6f); // 1.2u step, 0.6u drift from origin
                byte[] wire = MakeWire(u,
                    new SyntheticDraw
                    {
                        Key = 0x9001ul, Flags = 0xA, Texture = "flare",
                        Center = new Vector3(10f + 0.3f * Mathf.Sin(t), 2f, 10f), Width = 8f, Height = 0f,
                        Colour = new Color(0.2f, 0.2f, 0.3f, 0.4f), UvOffset = t * 0.04f,
                    },
                    new SyntheticDraw
                    {
                        Key = 0x9002ul, Flags = 0xA, Texture = "flare",
                        Center = new Vector3(12f + 0.3f * Mathf.Cos(t), 2f, 10f), Width = 8f, Height = 0f,
                        Colour = new Color(0.2f, 0.2f, 0.3f, 0.4f), UvOffset = t * 0.04f,
                    },
                    new SyntheticDraw
                    {
                        Key = 0x9003ul, Flags = 0xA, Texture = "mushroom_glow",
                        Center = new Vector3(11f, 5f, 10f), Width = 16f, Height = 12f,
                        Colour = new Color(0.7f * slowPulse, 0.4f * slowPulse, 0.9f * slowPulse, 0.5f),
                    },
                    new SyntheticDraw
                    {
                        Key = 0x9100ul + u, Flags = 0xA, Texture = "torch_flame",
                        Center = new Vector3(40f + wobble, 5f, 10f), Width = 5f, Height = 7f,
                        Colour = new Color(0.8f * fastPulse, 0.5f * fastPulse, 0.2f * fastPulse, 0.5f),
                    });
                Assert.That(frame.Decode(wire, wire.Length), Is.True);
                clf.Observe(frame, idOf);
            }

            Assert.That(clf.IsFlickering("mtgz07-fp3"), Is.True, "mixed 3D mushroom glow + flat flares must not be disqualified as a flat water ripple");
            Assert.That(clf.IsFlickering("ptkl10-fp43"), Is.True, "compact dancing torch flame must stay stably picked on Path 2");
        }

        // Lane B423: mtgz07 as the live run showed it. The mushroom glow (fp7) pulses on one persistent draw and throws
        // short-lived flare particles, each a new ppp object, so a new draw key (the program in the low word, the object
        // in the high). The flare program is fp0's too, whose bubbles rise at game speed. A particle drawn in the update
        // it dies has no owner: fxowner resolves owners at the update's end.
        private const uint GlowProg = 0x1001, FlareProg = 0x3000, Glow8Prog = 0x4001;
        private static readonly Vector3 GlowAt = new Vector3(182f, 51f, 288f);
        private static readonly Vector3 BubbleAt = new Vector3(40f, 10f, 120f);
        private static readonly Vector3 Glow8At = new Vector3(120f, 51f, 288f);

        private static ulong KeyOf(uint prog, uint obj) => ((ulong)obj << 32) | prog;

        private sealed class MtgzScene
        {
            public readonly System.Collections.Generic.List<SyntheticDraw> Draws = new System.Collections.Generic.List<SyntheticDraw>();
            public readonly System.Collections.Generic.List<uint> Owners = new System.Collections.Generic.List<uint>();
            public readonly System.Collections.Generic.List<string> Kinds = new System.Collections.Generic.List<string>();

            public void Add(string kind, uint owner, SyntheticDraw d)
            {
                Kinds.Add(kind);
                Owners.Add(owner);
                Draws.Add(d);
            }
        }

        private static MtgzScene Mtgz07At(uint u, bool fp8Pulses, bool loneFlare, bool loneBubble)
        {
            var s = new MtgzScene();
            float pulse = 0.5f + 0.35f * Mathf.Sin(u * 0.5f);
            s.Add("glow", FieldOwner(7), new SyntheticDraw
            {
                Key = KeyOf(GlowProg, 0x5000), Flags = 0xA, Texture = "glow_crystal", Center = GlowAt, Width = 12f, Height = 16f,
                Colour = new Color(0.4f * pulse, 0.3f * pulse, 0.8f * pulse, 0.5f),
            });
            // one flare an update, each 4 updates long: owned for 3, then drawn once more without an owner as it dies
            for (uint born = u - 3; born <= u; born++)
            {
                uint age = u - born;
                s.Add(age == 3 ? "flare-dying" : "flare", age == 3 ? 0u : FieldOwner(7), new SyntheticDraw
                {
                    Key = KeyOf(FlareProg, 0x10000 + born), Flags = 0xA, Texture = "flare",
                    Center = GlowAt + new Vector3(0.5f * age, 1f, 0f), Width = 3f, Height = 3f,
                    Colour = new Color(0.3f, 0.3f, 0.5f, 0.5f),
                });
            }
            // fp0's bubble, on the flare program, rising (game speed)
            s.Add("bubble", FieldOwner(0), new SyntheticDraw
            {
                Key = KeyOf(FlareProg, 0x900000 + u / 8), Flags = 0xA, Texture = "bubble",
                Center = BubbleAt + new Vector3(0f, (u % 8) * 4f, 0f), Width = 2f, Height = 2f,
                Colour = new Color(0.3f, 0.4f, 0.5f, 0.5f),
            });
            // a flare born and gone within one update: never seen with an owner
            if (loneFlare)
                s.Add("flare-lone", 0u, new SyntheticDraw
                {
                    Key = KeyOf(FlareProg, 0x700000 + u), Flags = 0xA, Texture = "flare", Center = GlowAt + new Vector3(0f, 2f, 0f),
                    Width = 3f, Height = 3f, Colour = new Color(0.3f, 0.3f, 0.5f, 0.5f),
                });
            // the same for a bubble, by the bubbles: game speed
            if (loneBubble)
                s.Add("bubble-lone", 0u, new SyntheticDraw
                {
                    Key = KeyOf(FlareProg, 0x600000 + u), Flags = 0xA, Texture = "bubble", Center = BubbleAt + new Vector3(0f, 3f, 0f),
                    Width = 2f, Height = 2f, Colour = new Color(0.3f, 0.4f, 0.5f, 0.5f),
                });
            if (fp8Pulses)
            {
                float p8 = 0.5f + 0.35f * Mathf.Sin(u * 0.4f);
                s.Add("glow8", FieldOwner(8), new SyntheticDraw
                {
                    Key = KeyOf(Glow8Prog, 0x5100), Flags = 0xA, Texture = "glow_crystal", Center = Glow8At, Width = 12f, Height = 16f,
                    Colour = new Color(0.4f * p8, 0.3f * p8, 0.8f * p8, 0.5f),
                });
            }
            return s;
        }

        private static MtgzScene FeedMtgz07(EffectDrawView view, Texture2D tex, uint u, double speed,
            bool fp8Pulses = false, bool loneFlare = false, bool loneBubble = false)
        {
            var s = Mtgz07At(u, fp8Pulses, loneFlare, loneBubble);
            var wire = MakeWire(u, s.Draws.ToArray());
            Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
            view.AtOneTakeForTest("/map/mtgz/mtgz07/", s.Owners.ToArray(), u, tex, null, speed);
            return s;
        }

        private static bool HeldKind(string kind) => kind.StartsWith("glow", StringComparison.Ordinal) || kind.StartsWith("flare", StringComparison.Ordinal);

        [Test]
        public void HeldLightStaysHeldForEveryParticleAtX3AfterAnX1Hold()
        {
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            try
            {
                for (uint u = 100; u < 160; u++) FeedMtgz07(view, tex, u, 1);
                Assert.That(view.IsAtOneForCensus("mtgz07-fp7"), Is.True, "the glow is found at ×1");
                Assert.That(view.IsAtOneForCensus("mtgz07-fp0"), Is.False, "the bubbles stay at game speed");
                // 740 updates at ×3: more dying flares (each a new draw key) than B331's 512-key memory held
                int dying = 0, leaked = 0, bubblesHeld = 0;
                uint firstLeak = 0;
                for (uint u = 160; u < 900; u++)
                {
                    var s = FeedMtgz07(view, tex, u, 3);
                    for (int i = 0; i < s.Kinds.Count; i++)
                    {
                        bool skips = view.AtOneSkipsDrawForTest(i);
                        if (s.Kinds[i] == "flare-dying") dying++;
                        if (HeldKind(s.Kinds[i]) && !skips)
                        {
                            leaked++;
                            if (firstLeak == 0) firstLeak = u;
                        }
                        else if (!HeldKind(s.Kinds[i]) && skips) bubblesHeld++;
                    }
                }
                Assert.That(dying, Is.GreaterThan(512));
                Assert.That(leaked, Is.EqualTo(0),
                    $"{leaked} draw(s) of the held glow went to the game's clock at ×3 (first at update {firstLeak})");
                Assert.That(bubblesHeld, Is.EqualTo(0), "the bubbles sharing the flare program stay at game speed");
                Assert.That(view.IsAtOneForCensus("mtgz07-fp7"), Is.True, "still held after 740 updates at ×3");
                Assert.That(view.AtOneShown().Draws, Is.GreaterThan(0));
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void TransientFlareAndANewlyFoundLightDoNotDropTheHold()
        {
            AlwaysAtOne.Forced = true;
            var view = new EffectDrawView();
            var tex = new Texture2D(1, 1);
            try
            {
                for (uint u = 100; u < 160; u++) FeedMtgz07(view, tex, u, 1);
                Assert.That(view.IsAtOneForCensus("mtgz07-fp7"), Is.True, "the glow is found at ×1");
                // at ×3: flares born and gone within one update by the glow, bubbles likewise by the bubbles, and a second
                // light (fp8) that starts pulsing at ×3 and is found there
                int leaked = 0, bubblesHeld = 0, lone = 0;
                uint firstLeak = 0, fp8HeldAt = 0;
                for (uint u = 160; u < 400; u++)
                {
                    var s = FeedMtgz07(view, tex, u, 3, fp8Pulses: u >= 200, loneFlare: u % 5 == 0, loneBubble: u % 7 == 0);
                    for (int i = 0; i < s.Kinds.Count; i++)
                    {
                        bool skips = view.AtOneSkipsDrawForTest(i);
                        if (s.Kinds[i] == "glow8")
                        {
                            if (skips && fp8HeldAt == 0) fp8HeldAt = u;
                            continue;
                        }
                        if (s.Kinds[i] == "flare-lone") lone++;
                        if (HeldKind(s.Kinds[i]) && !skips)
                        {
                            leaked++;
                            if (firstLeak == 0) firstLeak = u;
                        }
                        else if (!HeldKind(s.Kinds[i]) && skips) bubblesHeld++;
                    }
                }
                Assert.That(lone, Is.GreaterThan(40));
                Assert.That(fp8HeldAt, Is.Not.EqualTo(0u), "the light that starts pulsing at ×3 is found and held");
                Assert.That(leaked, Is.EqualTo(0),
                    $"{leaked} draw(s) of the held glow went to the game's clock (first at update {firstLeak}; fp8 held from {fp8HeldAt})");
                Assert.That(bubblesHeld, Is.EqualTo(0), "bubbles (owned or not) stay at game speed");
                Assert.That(view.IsAtOneForCensus("mtgz07-fp7"), Is.True);
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }
    }
}
