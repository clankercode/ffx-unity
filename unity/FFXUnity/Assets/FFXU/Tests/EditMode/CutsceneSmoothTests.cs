// FFXU (lane B195, cutscene-smooth): EditMode tests for smooth screen-filter and look interpolation.
#nullable enable
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class CutsceneSmoothTests
    {
        private static Snapshot MakeFilterSnapshot(int slot, int mode, int frames, int level, byte r = 255, byte g = 255, byte b = 255)
        {
            var s = new Snapshot();
            s.Effects.Filters.Add(new ScreenFilter
            {
                Active = true,
                Slot = (byte)slot,
                Mode = (byte)mode,
                Frames = (short)frames,
                Level = (short)level,
                Color = new byte[] { r, g, b },
            });
            return s;
        }

        [Test]
        public void TheSelfTestsInitialBootWaitsTwoMinutes()
        {
            // B205: 60 s ran out on a cold data folder; 120 s like the other self-tests (B128)
            Assert.AreEqual(120.0, CutsceneSmoothSelfTest.InitialBootSeconds);
            Assert.AreEqual(SelfTestProgress.BootStallSeconds, CutsceneSmoothSelfTest.InitialBootSeconds);
        }

        [Test]
        public void ScreenFilterBlendsFadeSmoothlyBetweenSnapshots()
        {
            var view = new ScreenFilterView();
            // Mode 2 (from black): alpha = 1 - (127 - (frames * 127) / total) / 127
            var prev = MakeFilterSnapshot(4, 2, 10, 20);
            var cur = MakeFilterSnapshot(4, 2, 8, 20);
            float aPrev = ScreenFilterView.Alpha(2, 10, 20);
            float aCur = ScreenFilterView.Alpha(2, 8, 20);
            Assert.Greater(aPrev, aCur);

            view.Tick(prev, cur, 0.5f, cut: false);
            Assert.IsTrue(view.Visible);
            Assert.That(view.Shown[4].Colour.a, Is.EqualTo(Mathf.Lerp(aPrev, aCur, 0.5f)).Within(1e-4f));
            Assert.IsFalse(view.Shown[4].Subtract);

            // On a cut, snap directly to current without blending.
            view.Tick(prev, cur, 0.5f, cut: true);
            Assert.That(view.Shown[4].Colour.a, Is.EqualTo(aCur).Within(1e-4f));
        }

        [Test]
        public void ScreenFilterBlendsFadeStartAndEndWithoutPopping()
        {
            var view = new ScreenFilterView();
            var empty = new Snapshot();
            var active = MakeFilterSnapshot(4, 3, 5, 10);
            float aActive = ScreenFilterView.Alpha(3, 5, 10);

            // Starting a fade: scales from 0 -> aActive.
            view.Tick(empty, active, 0.25f, cut: false);
            Assert.IsTrue(view.Visible);
            Assert.That(view.Shown[4].Colour.a, Is.EqualTo(aActive * 0.25f).Within(1e-4f));

            // Ending a fade: scales from aActive -> 0.
            view.Tick(active, empty, 0.75f, cut: false);
            Assert.IsTrue(view.Visible);
            Assert.That(view.Shown[4].Colour.a, Is.EqualTo(aActive * 0.25f).Within(1e-4f));

            // At alpha = 1, fully gone.
            view.Tick(active, empty, 1f, cut: false);
            Assert.IsFalse(view.Visible);
        }

        [Test]
        public void ScreenFilterSnapsWhenSubtractModeChanges()
        {
            var view = new ScreenFilterView();
            var addFilter = MakeFilterSnapshot(1, 7, 1, 64, 128, 64, 32);
            var subFilter = MakeFilterSnapshot(1, 8, 1, 100, 200, 100, 50);

            view.Tick(addFilter, subFilter, 0.5f, cut: false);
            Assert.IsTrue(view.Visible);
            Assert.IsTrue(view.Shown[1].Subtract);
            Assert.That(view.Shown[1].Colour.a, Is.EqualTo(ScreenFilterView.Alpha(8, 1, 100)).Within(1e-4f));
        }

        [Test]
        public void ClassicMaterialsLookDiffersAndBlendsBackgroundAndFog()
        {
            var a = new Look
            {
                Valid = true,
                ColourScale = Vector4.one,
                FogColour = new Vector4(0f, 0f, 0f, 1f),
                FogNear = 100f,
                FogFar = 1000f,
                FogCurve = 1f,
                FogLimit = 1f,
                Ambient = new Vector4(0.2f, 0.2f, 0.2f, 1f),
                Background = new Vector3(0.1f, 0.2f, 0.3f),
            };
            var b = new Look
            {
                Valid = true,
                ColourScale = Vector4.one,
                FogColour = new Vector4(0.8f, 0.4f, 0.2f, 1f),
                FogNear = 300f,
                FogFar = 2000f,
                FogCurve = 1f,
                FogLimit = 1f,
                Ambient = new Vector4(0.6f, 0.6f, 0.6f, 1f),
                Background = new Vector3(0.5f, 0.6f, 0.7f),
            };

            Assert.IsFalse(ClassicMaterials.LookDiffers(a, a));
            Assert.IsTrue(ClassicMaterials.LookDiffers(a, b));

            ClassicMaterials.SetLook(a, b, 0.5f, cut: false, out var bgMid);
            Assert.That(bgMid.x, Is.EqualTo(0.3f).Within(1e-5f));
            Assert.That(bgMid.y, Is.EqualTo(0.4f).Within(1e-5f));
            Assert.That(bgMid.z, Is.EqualTo(0.5f).Within(1e-5f));
            var fog = Shader.GetGlobalVector("_ffx_fog");
            Assert.That(fog.x, Is.EqualTo(200f).Within(1e-3f));
            Assert.That(fog.y, Is.EqualTo(1500f).Within(1e-3f));

            // Cut snaps to b.
            ClassicMaterials.SetLook(a, b, 0.5f, cut: true, out var bgCut);
            Assert.That(bgCut.x, Is.EqualTo(0.5f).Within(1e-5f));
        }
    }
}
