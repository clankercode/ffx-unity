// FFXU (lane R7, shadows): the light rule, prop bounds, material gating and setting parsing.
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    public class ShadowRuleTests
    {
        [Test]
        public void FromAnglesProducesUnitTravelVectors()
        {
            var north = ShadowRule.FromAngles(0, 0);
            Assert.That(Vector3.Distance(north, Vector3.forward), Is.LessThan(1e-5f));
            var east = ShadowRule.FromAngles(0, 90);
            Assert.That(Vector3.Distance(east, Vector3.right), Is.LessThan(1e-5f));
            var down = ShadowRule.FromAngles(90, 0);
            Assert.That(Vector3.Distance(down, Vector3.down), Is.LessThan(1e-5f));
            Assert.That(ShadowRule.Elevation(Vector3.zero), Is.EqualTo(0));
        }

        [Test]
        public void TravelIsAgainstTheShaderVectorAndKeepsItsBearing()
        {
            // the shader lights n by dot(L, n): L towards the light; light from the +x side, 55° up, travels to -x, down
            var toward = ShadowRule.FromAngles(55, 270) * -1; // travel to -x means towards light is +x and up
            var travel = ShadowRule.Travel(toward);
            Assert.That(travel.magnitude, Is.EqualTo(1).Within(1e-4f));
            Assert.That(travel.y, Is.LessThan(0), "travels downwards");
            Assert.That(travel.x, Is.LessThan(0), "away from the light's side");
            Assert.That(travel.z, Is.EqualTo(0).Within(1e-4f));
            Assert.That(ShadowRule.Elevation(travel), Is.EqualTo(55).Within(.01f));
        }

        [Test]
        public void ElevationIsClampedToASunLikeHeight()
        {
            Assert.That(ShadowRule.Elevation(ShadowRule.Travel(-ShadowRule.FromAngles(5, 100))), Is.EqualTo(ShadowRule.MinElevation).Within(.01f));
            Assert.That(ShadowRule.Elevation(ShadowRule.Travel(-ShadowRule.FromAngles(89, 100))), Is.EqualTo(ShadowRule.MaxElevation).Within(.01f));
            // a light from below still casts downwards
            Assert.That(ShadowRule.Elevation(ShadowRule.Travel(-ShadowRule.FromAngles(-30, 100))), Is.EqualTo(ShadowRule.MinElevation).Within(.01f));
        }

        [Test]
        public void WithElevationKeepsTheBearing()
        {
            var t = ShadowRule.WithElevation(ShadowRule.FromAngles(44, 121), 20);
            Assert.That(ShadowRule.Elevation(t), Is.EqualTo(20).Within(.01f));
            Assert.That(Mathf.Atan2(t.x, t.z) * Mathf.Rad2Deg, Is.EqualTo(121).Within(.01f));
            Assert.That(t.magnitude, Is.EqualTo(1).Within(1e-4f));
        }

        [Test]
        public void BearingSurvivesTheClampAndVerticalUsesDefaultBearing()
        {
            var raw = -ShadowRule.FromAngles(10, 123);
            var t = ShadowRule.Travel(raw);
            Assert.That(Mathf.Atan2(t.x, t.z) * Mathf.Rad2Deg, Is.EqualTo(123).Within(.05f));

            var neg = ShadowRule.Travel(-ShadowRule.FromAngles(85, -120));
            Assert.That(Mathf.Atan2(neg.x, neg.z) * Mathf.Rad2Deg, Is.EqualTo(-120).Within(.05f));

            var overhead = ShadowRule.Travel(Vector3.up);
            Assert.That(ShadowRule.Elevation(overhead), Is.EqualTo(ShadowRule.MaxElevation).Within(.01f));
            Assert.That(Mathf.Atan2(overhead.x, overhead.z) * Mathf.Rad2Deg, Is.EqualTo(ShadowRule.DefaultBearing).Within(.05f));

            var below = ShadowRule.Travel(Vector3.down);
            Assert.That(ShadowRule.Elevation(below), Is.EqualTo(ShadowRule.MinElevation).Within(.01f));
            Assert.That(Mathf.Atan2(below.x, below.z) * Mathf.Rad2Deg, Is.EqualTo(ShadowRule.DefaultBearing).Within(.05f));
        }

        [Test]
        public void NoKeyLightOrNonFiniteGivesTheDefaultSun()
        {
            var t = ShadowRule.Travel(Vector3.zero);
            Assert.That(ShadowRule.Elevation(t), Is.EqualTo(ShadowRule.DefaultElevation).Within(.01f));
            Assert.That(Mathf.Atan2(t.x, t.z) * Mathf.Rad2Deg, Is.EqualTo(ShadowRule.DefaultBearing).Within(.05f));
            Assert.That(ShadowRule.Travel(new Vector3(float.NaN, 1, 0)), Is.EqualTo(t));
            Assert.That(ShadowRule.Travel(new Vector3(float.PositiveInfinity, 0, 0)), Is.EqualTo(t));
        }

        [Test]
        public void StrengthFollowsTheKeyAgainstTheAmbientAndGuardsNonFinite()
        {
            var ambient = new Vector3(.4f, .4f, .4f);
            Assert.That(ShadowRule.Strength(Vector3.zero, ambient), Is.EqualTo(0));
            Assert.That(ShadowRule.Strength(new Vector3(.05f, .05f, .05f), Vector3.zero), Is.EqualTo(0), "below key threshold: none");
            Assert.That(ShadowRule.Strength(new Vector3(.1f, .1f, .1f), ambient), Is.EqualTo(0).Within(1e-4f), "a weak key: none");
            Assert.That(ShadowRule.Strength(new Vector3(.9f, .9f, .9f), ambient), Is.EqualTo(ShadowRule.MaxStrength).Within(1e-3f), "a sunny room");
            // dim / flat-lit room with a real key light keeps at least MinStrength (contact-shadow floor)
            float dim = ShadowRule.Strength(new Vector3(.15f, .15f, .15f), ambient);
            Assert.That(dim, Is.GreaterThanOrEqualTo(ShadowRule.MinStrength).And.LessThan(ShadowRule.MaxStrength));
            float mid = ShadowRule.Strength(new Vector3(.4f, .4f, .4f), ambient);
            Assert.That(mid, Is.GreaterThan(dim).And.LessThan(ShadowRule.MaxStrength));
            // RGB luminance weights: green contributes more than blue
            Assert.That(ShadowRule.Strength(new Vector3(0, .5f, 0), ambient), Is.GreaterThan(ShadowRule.Strength(new Vector3(0, 0, .5f), ambient)));
            // negative or non-finite inputs never produce NaN
            Assert.That(ShadowRule.Strength(new Vector3(.5f, .5f, .5f), new Vector3(-1, -1, -1)), Is.EqualTo(ShadowRule.MaxStrength).Within(1e-4f));
            Assert.That(ShadowRule.Strength(new Vector3(.5f, .5f, .5f), new Vector3(float.NaN, 0, 0)), Is.EqualTo(ShadowRule.MaxStrength).Within(1e-4f));
            Assert.That(ShadowRule.Strength(new Vector3(float.NaN, 1, 1), ambient), Is.EqualTo(0));
            Assert.That(ShadowRule.Strength(new Vector3(float.PositiveInfinity, 1, 1), ambient), Is.EqualTo(0));
        }

        [Test]
        public void FallbackChoosesBlobShadowsWhenNoClearKeyLightOrLayersOnly()
        {
            var dir = -ShadowRule.FromAngles(50, 30);
            var amb = new Vector3(.4f, .4f, .4f);
            Assert.IsTrue(ShadowRule.HasClearKeyLight(dir, new Vector3(.6f, .6f, .6f), amb));
            Assert.IsTrue(ShadowRule.HasClearKeyLight(dir, new Vector3(.15f, .15f, .15f), amb), "dim key above share floor still clear");
            Assert.IsFalse(ShadowRule.HasClearKeyLight(Vector3.zero, Vector3.one, amb), "zero direction: no clear key");
            Assert.IsFalse(ShadowRule.HasClearKeyLight(new Vector3(float.NaN, 1, 0), Vector3.one, amb), "non-finite direction");
            Assert.IsFalse(ShadowRule.HasClearKeyLight(dir, new Vector3(.08f, .08f, .08f), amb), "key luminance too faint");
            Assert.IsFalse(ShadowRule.HasClearKeyLight(dir, new Vector3(.12f, .12f, .12f), new Vector3(.6f, .6f, .6f)), "key share too flat");

            // Remastered High/Low: real-time when clear key + 3D floor + positive strength; blob fallback otherwise
            Assert.IsFalse(ShadowRule.ShouldFallbackToGroundShadow(ShadowLevel.High, classic: false, hasClearKeyLight: true, layersOnly: false, strength: .45f));
            Assert.IsFalse(ShadowRule.ShouldFallbackToGroundShadow(ShadowLevel.Low, classic: false, hasClearKeyLight: true, layersOnly: false, strength: .34f));
            Assert.IsTrue(ShadowRule.ShouldFallbackToGroundShadow(ShadowLevel.High, classic: false, hasClearKeyLight: false, layersOnly: false, strength: .45f));
            Assert.IsTrue(ShadowRule.ShouldFallbackToGroundShadow(ShadowLevel.Low, classic: false, hasClearKeyLight: true, layersOnly: true, strength: .55f));
            Assert.IsTrue(ShadowRule.ShouldFallbackToGroundShadow(ShadowLevel.High, classic: false, hasClearKeyLight: true, layersOnly: false, strength: 0f));
            Assert.IsTrue(ShadowRule.ShouldFallbackToGroundShadow(ShadowLevel.High, classic: false, hasClearKeyLight: true, layersOnly: false, strength: float.NaN));

            // Classic and Shadows Off already use B57 directly, so the real-time fallback flag stays false
            Assert.IsFalse(ShadowRule.ShouldFallbackToGroundShadow(ShadowLevel.High, classic: true, hasClearKeyLight: false, layersOnly: true, strength: 0f));
            Assert.IsFalse(ShadowRule.ShouldFallbackToGroundShadow(ShadowLevel.Off, classic: false, hasClearKeyLight: false, layersOnly: true, strength: 0f));
        }

        [Test]
        public void FallbackHysteresisAndDwellPreventMidRoomPopping()
        {
            var dir = -ShadowRule.FromAngles(50, 30);
            var amb = new Vector3(.3f, .3f, .3f);
            var clearKey = new Vector3(.4f, .4f, .4f);       // lum 0.40, share 0.57 (clear)
            var bandKey = new Vector3(.10f, .10f, .10f);     // lum 0.10, share 0.25 (inside hysteresis band [0.08..0.12))
            var darkKey = new Vector3(.04f, .04f, .04f);     // lum 0.04, share 0.12 (below exit threshold)

            float pending = 0f;
            // Room entry snaps immediately to real-time when clear key is present.
            bool fb = ShadowRule.UpdateFallback(true, ref pending, snap: true, ShadowLevel.High, false, false, dir, clearKey, amb, .5f, .016f);
            Assert.IsFalse(fb);
            Assert.That(pending, Is.EqualTo(0f));

            // Minor dip into the hysteresis band never switches or accumulates dwell while walking in the same room.
            for (int i = 0; i < 120; i++)
                fb = ShadowRule.UpdateFallback(fb, ref pending, snap: false, ShadowLevel.High, false, false, dir, bandKey, amb, 0f, .016f);
            Assert.IsFalse(fb, "hysteresis band keeps real-time active");
            Assert.That(pending, Is.EqualTo(0f));

            // Brief drop below the exit threshold (< FallbackDwell) does not pop into fallback, and clears when light returns.
            fb = ShadowRule.UpdateFallback(fb, ref pending, snap: false, ShadowLevel.High, false, false, dir, darkKey, amb, 0f, .3f);
            Assert.IsFalse(fb, "brief dip below dwell must not flip");
            Assert.That(pending, Is.GreaterThan(0f));
            fb = ShadowRule.UpdateFallback(fb, ref pending, snap: false, ShadowLevel.High, false, false, dir, clearKey, amb, .5f, .016f);
            Assert.IsFalse(fb);
            Assert.That(pending, Is.EqualTo(0f), "recovery resets pending dwell timer");

            // Sustained darkness (>= FallbackDwell) transitions cleanly to fallback.
            fb = ShadowRule.UpdateFallback(fb, ref pending, snap: false, ShadowLevel.High, false, false, dir, darkKey, amb, 0f, .4f);
            Assert.IsFalse(fb);
            fb = ShadowRule.UpdateFallback(fb, ref pending, snap: false, ShadowLevel.High, false, false, dir, darkKey, amb, 0f, .4f);
            Assert.IsTrue(fb, "sustained loss of key light enters blob fallback");
            Assert.That(pending, Is.EqualTo(0f));

            // Mid-room recovery requires the full clear-key bar (bandKey alone stays in fallback) and dwell time.
            fb = ShadowRule.UpdateFallback(fb, ref pending, snap: false, ShadowLevel.High, false, false, dir, bandKey, amb, 0f, 1.0f);
            Assert.IsTrue(fb, "hysteresis band does not exit fallback");
            fb = ShadowRule.UpdateFallback(fb, ref pending, snap: false, ShadowLevel.High, false, false, dir, clearKey, amb, .5f, .4f);
            Assert.IsTrue(fb, "brief flash does not exit fallback");
            fb = ShadowRule.UpdateFallback(fb, ref pending, snap: false, ShadowLevel.High, false, false, dir, clearKey, amb, .5f, .4f);
            Assert.IsFalse(fb, "sustained clear key exits fallback");

            // 2D-layer-only rooms always snap to fallback immediately; Classic and Off always return false.
            Assert.IsTrue(ShadowRule.UpdateFallback(false, ref pending, snap: false, ShadowLevel.High, false, layersOnly: true, dir, clearKey, amb, .5f, .016f));
            Assert.IsFalse(ShadowRule.UpdateFallback(true, ref pending, snap: false, ShadowLevel.High, classic: true, layersOnly: true, dir, darkKey, amb, 0f, .016f));
            Assert.IsFalse(ShadowRule.UpdateFallback(true, ref pending, snap: false, ShadowLevel.Off, classic: false, layersOnly: true, dir, darkKey, amb, 0f, .016f));
        }

        [Test]
        public void TheTableOverridesStrengthAndDirectionAndUnknownRoomsUseTheRule()
        {
            ShadowRule.Table["test99"] = new ShadowRule.Entry(elevation: 50, strength: .2f);
            ShadowRule.Table["test98"] = new ShadowRule.Entry(bearing: -45);
            ShadowRule.Table["test97"] = new ShadowRule.Entry(strength: 2.5f);
            try
            {
                var l = ShadowRule.For("/map/test/test99/", -ShadowRule.FromAngles(70, 10), Vector3.one, Vector3.zero);
                Assert.That(l.Strength, Is.EqualTo(.2f).Within(1e-5f));
                Assert.That(ShadowRule.Elevation(l.Travel), Is.EqualTo(50).Within(.01f));
                Assert.That(Mathf.Atan2(l.Travel.x, l.Travel.z) * Mathf.Rad2Deg, Is.EqualTo(10).Within(.05f), "the game's bearing kept");

                var b = ShadowRule.For("/map/test/test98/", -ShadowRule.FromAngles(58, 10), Vector3.one, Vector3.zero);
                Assert.That(ShadowRule.Elevation(b.Travel), Is.EqualTo(58).Within(.01f), "the game's elevation kept");
                Assert.That(Mathf.Atan2(b.Travel.x, b.Travel.z) * Mathf.Rad2Deg, Is.EqualTo(-45).Within(.05f));
                Assert.That(b.Strength, Is.EqualTo(ShadowRule.MaxStrength).Within(1e-4f));

                var clamped = ShadowRule.For("/map/test/test97/", -ShadowRule.FromAngles(60, 20), Vector3.one, Vector3.zero);
                Assert.That(clamped.Strength, Is.EqualTo(1).Within(1e-5f));
            }
            finally
            {
                ShadowRule.Table.Remove("test99");
                ShadowRule.Table.Remove("test98");
                ShadowRule.Table.Remove("test97");
            }

            // built-in table rooms keep their tuned strength and unknown rooms fall back to the rule
            var hut = ShadowRule.For("/map/bsvr/bsvr02/", -ShadowRule.FromAngles(55, 20), Vector3.one, Vector3.zero);
            Assert.That(hut.Strength, Is.EqualTo(.3f).Within(1e-5f));
            var night = ShadowRule.For("/map/zkrn/zkrn00/", -ShadowRule.FromAngles(-5, 20), Vector3.one, Vector3.zero);
            Assert.That(night.Strength, Is.EqualTo(.25f).Within(1e-5f));
            Assert.That(ShadowRule.Elevation(night.Travel), Is.EqualTo(ShadowRule.MinElevation).Within(.01f));
            var unknown = ShadowRule.For("/map/luca/luca06/", -ShadowRule.FromAngles(50, 80), Vector3.one, new Vector3(.2f, .2f, .2f));
            Assert.That(unknown.Strength, Is.EqualTo(ShadowRule.MaxStrength).Within(1e-4f));
            Assert.That(ShadowRule.Elevation(unknown.Travel), Is.EqualTo(50).Within(.01f));
        }

        [Test]
        public void LevelKeyIsTheShortName()
        {
            Assert.AreEqual("bsil00", ShadowRule.Key("/map/bsil/bsil00/"));
            Assert.AreEqual("bsil00", ShadowRule.Key("/map/bsil/bsil00"));
            Assert.AreEqual("bsil00", ShadowRule.Key("bsil00"));
            Assert.AreEqual("", ShadowRule.Key(""));
            Assert.AreEqual("", ShadowRule.Key(null));
        }

        [Test]
        public void ParseEffectiveLabelAndUserSettingsOverride()
        {
            Assert.AreEqual(ShadowLevel.Off, ShadowRule.Parse("OFF", ShadowLevel.High));
            Assert.AreEqual(ShadowLevel.Off, ShadowRule.Parse("0", ShadowLevel.High));
            Assert.AreEqual(ShadowLevel.Off, ShadowRule.Parse("false", ShadowLevel.High));
            Assert.AreEqual(ShadowLevel.Low, ShadowRule.Parse(" low ", ShadowLevel.High));
            Assert.AreEqual(ShadowLevel.Low, ShadowRule.Parse("1", ShadowLevel.High));
            Assert.AreEqual(ShadowLevel.High, ShadowRule.Parse("high", ShadowLevel.Off));
            Assert.AreEqual(ShadowLevel.High, ShadowRule.Parse("2", ShadowLevel.Off));
            Assert.AreEqual(ShadowLevel.High, ShadowRule.Parse("on", ShadowLevel.Off));
            Assert.AreEqual(ShadowLevel.High, ShadowRule.Parse("true", ShadowLevel.Off));
            Assert.AreEqual(ShadowLevel.Low, ShadowRule.Parse("nonsense", ShadowLevel.Low));
            Assert.AreEqual(ShadowLevel.Low, ShadowRule.Parse(null, ShadowLevel.Low));

            Assert.AreEqual(ShadowLevel.Off, ShadowSettings.Effective(2, classic: true));
            Assert.AreEqual(ShadowLevel.High, ShadowSettings.Effective(2, classic: false));
            Assert.AreEqual(ShadowLevel.Off, ShadowSettings.Effective(-5, classic: false));
            Assert.AreEqual(ShadowLevel.High, ShadowSettings.Effective(99, classic: false));

            Assert.AreEqual("Off (Classic look)", ShadowSettings.Label(2, classic: true, commandLine: false));
            Assert.AreEqual("Low (this run)", ShadowSettings.Label(1, classic: false, commandLine: true));
            Assert.AreEqual("High", ShadowSettings.Label(2, classic: false, commandLine: false));

            var low = ShadowSettings.For(ShadowLevel.Low);
            var high = ShadowSettings.For(ShadowLevel.High);
            Assert.AreEqual(1024, low.Resolution);
            Assert.AreEqual(2, low.Cascades);
            Assert.AreEqual(400f, low.Distance);
            Assert.That(low.Distance * low.Cascade2Split, Is.GreaterThanOrEqualTo(120f), "cascade 0 covers third-person zooms on Low");
            Assert.AreEqual(2048, high.Resolution);
            Assert.AreEqual(4, high.Cascades);
            Assert.AreEqual(560f, high.Distance);
            Assert.That(high.Distance * high.Cascade4Split.x, Is.GreaterThanOrEqualTo(120f), "cascade 0 covers third-person zooms on High");
            Assert.That(high.DepthBias, Is.LessThan(0.25f), "calibrated for 7x7 soft PCF kernel without detaching feet");
            Assert.That(high.NormalBias, Is.LessThan(0.25f), "calibrated for 7x7 soft PCF kernel without shrinking legs");

            // ChangesPipeline reads the live look; pin Remastered so the machine's saved look (Classic) can't decide it
            LiveLook.ResetForTest(classic: false, pinned: false);
            try
            {
                Assert.IsFalse(ShadowSettings.ChangesPipeline(new UserSettings { Shadows = (int)ShadowLevel.Off }));
                Assert.IsTrue(ShadowSettings.ChangesPipeline(new UserSettings { Shadows = (int)ShadowLevel.Low }));
                Assert.IsTrue(ShadowSettings.ChangesPipeline(new UserSettings { Shadows = (int)ShadowLevel.High }));
            }
            finally { LiveLook.ForgetForTest(); }

            var prefs = new UserSettings { Shadows = 2 };
            var overridden = prefs.WithOverrides(k => k == "shadows" ? "low" : null, _ => false);
            Assert.AreEqual(1, overridden.Shadows);
            Assert.AreEqual(2, prefs.Shadows);
        }

        [Test]
        public void PropBoundsScaleAndRejectWallsOrEmptyMeshes()
        {
            // glTF map meshes live under MapScale (10): a 3-unit local prop is 30 game units (casts), a 6-unit wall is 60 (dropped)
            var mapScale = Matrix4x4.Scale(Vector3.one * ClassicLibrary.MapScale);
            var prop = ShadowSettings.WorldBoundsSize(new Bounds(Vector3.zero, new Vector3(3, 2, 3)), mapScale);
            Assert.That(prop, Is.EqualTo(new Vector3(30, 20, 30)));
            Assert.IsTrue(ShadowSettings.IsPropSized(prop));

            var wall = ShadowSettings.WorldBoundsSize(new Bounds(Vector3.zero, new Vector3(6, 3, 1)), mapScale);
            Assert.IsFalse(ShadowSettings.IsPropSized(wall));

            // a 45° rotation enlarges the AABB of a 3.5x3.5 local square (35*sqrt(2) ≈ 49.5 > 45)
            var rotated = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 45, 0), Vector3.one * ClassicLibrary.MapScale);
            var rotSize = ShadowSettings.WorldBoundsSize(new Bounds(Vector3.zero, new Vector3(3.5f, 1, 3.5f)), rotated);
            Assert.That(rotSize.x, Is.EqualTo(35f * Mathf.Sqrt(2f)).Within(.05f));
            Assert.IsFalse(ShadowSettings.IsPropSized(rotSize));

            // degenerate / empty / non-finite bounds never cast
            Assert.IsFalse(ShadowSettings.IsPropSized(Vector3.zero));
            Assert.IsFalse(ShadowSettings.IsPropSized(new Vector3(float.NaN, 10, 10)));
        }

        [Test]
        public void FlatCardsNeverCastButSolidPropsDo()
        {
            // lane B165: lchb13's door leaf (GLB 3.0 x 2.4 x 0.1: 30 x 24 x 1 units placed) threw a long hard blade across
            // the floor; posters, banners and floor decals are sheets too. Crates, pots and statues keep casting.
            var mapScale = Matrix4x4.Scale(Vector3.one * ClassicLibrary.MapScale);
            var door = new Bounds(Vector3.zero, new Vector3(3f, 2.4f, .1f));
            Assert.IsTrue(ShadowSettings.IsPropSized(ShadowSettings.WorldBoundsSize(door, mapScale)), "the door is prop-sized");
            Assert.IsTrue(ShadowSettings.IsFlatCard(ShadowSettings.OrientedSize(door, mapScale)));
            Assert.IsFalse(ShadowSettings.MapPartCasts(door, mapScale));

            var poster = new Bounds(Vector3.zero, new Vector3(0, .8f, 3f));
            Assert.IsFalse(ShadowSettings.MapPartCasts(poster, mapScale));
            var rug = new Bounds(Vector3.zero, new Vector3(2f, .02f, 2f));
            Assert.IsFalse(ShadowSettings.MapPartCasts(rug, mapScale));

            var crate = new Bounds(Vector3.zero, new Vector3(1f, 1f, 1f));
            Assert.IsTrue(ShadowSettings.MapPartCasts(crate, mapScale));
            var pot = new Bounds(Vector3.zero, new Vector3(.6f, .9f, .6f));
            Assert.IsTrue(ShadowSettings.MapPartCasts(pot, mapScale));
            // a thin pole is not a card: thin on two axes, its middle side is no wider than 2 units either
            var signpost = new Bounds(Vector3.zero, new Vector3(.3f, 3f, .3f));
            Assert.IsTrue(ShadowSettings.MapPartCasts(signpost, mapScale));
            // a slab 2.5 units thick is solid enough to cast
            var bench = new Bounds(Vector3.zero, new Vector3(3f, .25f, 1f));
            Assert.IsTrue(ShadowSettings.MapPartCasts(bench, mapScale));

            // turned 45° about the vertical, the door's world AABB is no longer thin, but its own axes still are
            var turned = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 45, 0), Vector3.one * ClassicLibrary.MapScale);
            Assert.IsFalse(ShadowSettings.IsFlatCard(ShadowSettings.WorldBoundsSize(door, turned)));
            Assert.IsTrue(ShadowSettings.IsFlatCard(ShadowSettings.OrientedSize(door, turned)));
            Assert.IsFalse(ShadowSettings.MapPartCasts(door, turned));

            Assert.IsFalse(ShadowSettings.IsFlatCard(Vector3.zero));
            Assert.IsFalse(ShadowSettings.IsFlatCard(new Vector3(float.NaN, 1, 1)));
        }

        [Test]
        public void ThinButDetailedPartsAreNotCards()
        {
            // lane B165 census: a gate of bars, a ship's wheel or a carved relief is as thin as a door, but its triangles
            // face sideways (bars) or are dense (relief); those keep casting. A door leaf or poster is a low-detail sheet.
            var size = new Vector3(1, 24, 30);
            Assert.AreEqual(0, ShadowSettings.ThinAxis(size));
            Assert.AreEqual(1, ShadowSettings.ThinAxis(new Vector3(5, .5f, 5)));
            Assert.AreEqual(2, ShadowSettings.ThinAxis(new Vector3(5, 6, .5f)));

            Assert.IsTrue(ShadowSettings.IsFlatCard(size, 1f, 228), "lchb13's door: 228 triangles over 720 units²");
            Assert.IsFalse(ShadowSettings.IsFlatCard(size, .31f, 228), "mostly sideways faces: bars, a wheel");
            Assert.IsFalse(ShadowSettings.IsFlatCard(size, 1f, 1500), "dense: a relief carved into a slab");
            Assert.IsFalse(ShadowSettings.IsFlatCard(new Vector3(10, 10, 10), 1f, 2), "not flat at all");
            Assert.IsFalse(ShadowSettings.IsFlatCard(size, float.NaN, 2));
            // an edge-on quad with no thickness still has a face
            Assert.IsTrue(ShadowSettings.IsFlatCard(new Vector3(0, 8, 30), 1f, 2));
        }

        [Test]
        public void SheetShareCountsAreaFacingTheThinAxis()
        {
            // a quad in the YZ plane faces X
            var quad = new[] { new Vector3(0, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 1, 1), new Vector3(0, 0, 1) };
            var quadTris = new[] { 0, 1, 2, 0, 2, 3 };
            Assert.That(ShadowSettings.SheetShare(quad, quadTris, Vector3.one, 0), Is.EqualTo(1).Within(1e-5f));
            Assert.That(ShadowSettings.SheetShare(quad, quadTris, Vector3.one, 1), Is.EqualTo(0).Within(1e-5f));

            // one bar of a gate (0.1 x 0.1 x 3): its front and back face X, but its two sides are as big: about half
            var bar = Box(new Vector3(.1f, .1f, 3f));
            float share = ShadowSettings.SheetShare(bar.v, bar.t, Vector3.one, 0);
            Assert.That(share, Is.LessThan(ShadowSettings.CardSheetShare));
            // a slab (door leaf) 0.1 thick: nearly all its area is the front and back
            var slab = Box(new Vector3(.1f, 2.4f, 3f));
            Assert.That(ShadowSettings.SheetShare(slab.v, slab.t, Vector3.one, 0), Is.GreaterThan(.9f));

            // the placed scale counts: squashing X shrinks the side faces, so more of the area faces X
            Assert.That(ShadowSettings.SheetShare(slab.v, slab.t, new Vector3(1, 1, 1), 0),
                Is.LessThan(ShadowSettings.SheetShare(slab.v, slab.t, new Vector3(.01f, 1, 1), 0) + 1e-5f));

            // empty, degenerate and out-of-range indices are ignored
            Assert.AreEqual(0, ShadowSettings.SheetShare(quad, new int[0], Vector3.one, 0));
            Assert.AreEqual(0, ShadowSettings.SheetShare(quad, new[] { 0, 0, 0 }, Vector3.one, 0));
            Assert.AreEqual(0, ShadowSettings.SheetShare(quad, new[] { 0, 1, 99 }, Vector3.one, 0));
        }

        [Test]
        public void CardMeshTestReadsTheMeshTriangles()
        {
            var mapScale = Matrix4x4.Scale(Vector3.one * ClassicLibrary.MapScale);
            var meshes = new System.Collections.Generic.List<Mesh>();
            try
            {
                // a door leaf (3.0 x 2.4 x 0.1, 12 triangles): a card
                var door = ToMesh(Box(new Vector3(3f, 2.4f, .1f)), meshes);
                Assert.IsTrue(ShadowSettings.IsCardMesh(door, mapScale));
                // turned 45° about the vertical it is still a card (its own axes)
                var turned = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 45, 0), Vector3.one * ClassicLibrary.MapScale);
                Assert.IsTrue(ShadowSettings.IsCardMesh(door, turned));

                // a gate of 10 upright bars across 3 units: flat by its bounds, but its faces point sideways
                var gate = new MeshData();
                for (int i = 0; i < 10; i++) gate.Add(Box(new Vector3(.1f, 2.4f, .1f)), new Vector3(-1.35f + .3f * i, 0, 0));
                var gateMesh = ToMesh(gate, meshes);
                Assert.IsTrue(ShadowSettings.IsFlatCard(ShadowSettings.OrientedSize(gateMesh.bounds, mapScale)), "flat by bounds");
                Assert.IsFalse(ShadowSettings.IsCardMesh(gateMesh, mapScale), "bars keep casting");

                // a crate is not flat, whatever its triangles
                var crate = ToMesh(Box(new Vector3(1f, 1f, 1f)), meshes);
                Assert.IsFalse(ShadowSettings.IsCardMesh(crate, mapScale));

                // B165 review: a mesh whose triangles can't be read keeps casting (its bounds alone can't tell a gate of
                // bars from a door, so the bars would have lost their shadow)
                var sealedGate = ToMesh(gate, meshes);
                sealedGate.UploadMeshData(true);
                Assert.IsFalse(sealedGate.isReadable);
                Assert.IsTrue(ShadowSettings.IsFlatCard(ShadowSettings.OrientedSize(sealedGate.bounds, mapScale)), "flat by bounds");
                Assert.IsFalse(ShadowSettings.IsCardMesh(sealedGate, mapScale), "unreadable: keeps casting");
            }
            finally
            {
                foreach (var m in meshes) UnityEngine.Object.DestroyImmediate(m);
            }
        }

        private sealed class MeshData
        {
            public readonly System.Collections.Generic.List<Vector3> v = new System.Collections.Generic.List<Vector3>();
            public readonly System.Collections.Generic.List<int> t = new System.Collections.Generic.List<int>();

            public void Add(MeshData other, Vector3 offset)
            {
                int b = v.Count;
                foreach (var p in other.v) v.Add(p + offset);
                foreach (var i in other.t) t.Add(i + b);
            }
        }

        private static MeshData Box(Vector3 size)
        {
            var d = new MeshData();
            var h = size * .5f;
            for (int axis = 0; axis < 3; axis++)
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    int u = (axis + 1) % 3, w = (axis + 2) % 3, b = d.v.Count;
                    for (int c = 0; c < 4; c++)
                    {
                        var p = Vector3.zero;
                        p[axis] = sign * h[axis];
                        p[u] = (c == 1 || c == 2 ? 1 : -1) * h[u];
                        p[w] = (c >= 2 ? 1 : -1) * h[w];
                        d.v.Add(p);
                    }
                    d.t.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
                }
            return d;
        }

        private static Mesh ToMesh(MeshData d, System.Collections.Generic.List<Mesh> owned)
        {
            var m = new Mesh();
            owned.Add(m);
            m.SetVertices(d.v);
            m.SetTriangles(d.t, 0);
            m.RecalculateBounds();
            return m;
        }

        [Test]
        public void SwappedFoliageAndMossMapMaterialsStillCountAsMapCasters()
        {
            // lane B65: Foliage/Flora swap FFXU/Classic/Map for their own copies on a room's first frame; switching
            // Shadows Off -> Low/High later re-runs ApplyMapCasters, which kept only the classic shader (bsvr00 21 -> 6)
            foreach (var name in new[] { "ClassicMap", "FoliageMap", "FloraMossMap", "FloraPathMap", "FloraLakeMap" })
            {
                var shader = Resources.Load<Shader>(name);
                Assert.IsNotNull(shader, name);
                var go = new GameObject("caster " + name);
                var material = new Material(shader);
                try
                {
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterial = material;
                    material.SetShaderPassEnabled("ShadowCaster", true);
                    Assert.IsTrue(ShadowSettings.HasMapShadowMaterial(r), shader.name);
                    material.SetShaderPassEnabled("ShadowCaster", false);
                    Assert.IsFalse(ShadowSettings.HasMapShadowMaterial(r), shader.name + " with its caster pass off");
                }
                finally
                {
                    Object.DestroyImmediate(go);
                    Object.DestroyImmediate(material);
                }
            }
            Assert.IsFalse(ShadowSettings.IsMapShader("FFXU/Classic/Character"));
            Assert.IsFalse(ShadowSettings.IsMapShader("FFXU/Foliage/Grass"));
        }

        [Test]
        public void CharacterGlassNeitherCastsNorReceivesWhileOpaqueCharacterDoes()
        {
            // lane B40 (rikku-goggles) + lane R7 (shadows): blended glass lenses stay off while opaque characters cast/receive
            var shader = Resources.Load<Shader>("ClassicCharacter");
            Assert.IsNotNull(shader);
            var opaque = new Material(shader);
            var glass = new Material(shader);
            try
            {
                opaque.SetFloat("_SrcBlend", (float)BlendMode.One);
                opaque.SetFloat("_DstBlend", (float)BlendMode.Zero);
                ShadowSettings.Material(opaque, "chr");
                Assert.That(opaque.GetFloat("_ShadowReceive"), Is.EqualTo(1));
                Assert.IsTrue(opaque.GetShaderPassEnabled("ShadowCaster"));

                glass.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                glass.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                glass.EnableKeyword("FFX_CHAR_GLASS");
                ShadowSettings.Material(glass, "chr");
                Assert.That(glass.GetFloat("_ShadowReceive"), Is.EqualTo(0));
                Assert.IsFalse(glass.GetShaderPassEnabled("ShadowCaster"));
            }
            finally
            {
                Object.DestroyImmediate(opaque);
                Object.DestroyImmediate(glass);
            }
        }

        [Test]
        public void RebuiltRoomRuleRaisesHorizontalFillLightsAndCapsIndoorStrength()
        {
            // Horizontal character fill light (0 deg, kami01) raises to RebuiltMinElevation (58 deg) and caps strength at 0.42
            var horiz = -ShadowRule.FromAngles(0f, 0f);
            var rebuilt = ShadowRule.For("/map/kami/kami01/", horiz, new Vector3(.8f, .8f, .8f), new Vector3(.3f, .3f, .3f), rebuiltRoom: true);
            Assert.That(ShadowRule.Elevation(rebuilt.Travel), Is.EqualTo(ShadowRule.RebuiltMinElevation).Within(.05f));
            Assert.That(rebuilt.Strength, Is.EqualTo(ShadowRule.RebuiltMaxStrength).Within(1e-4f));

            // Overhead light (90 deg, ptkl14) clamps to RebuiltMaxElevation (72 deg)
            var overhead = ShadowRule.For("/map/ptkl/ptkl14/", Vector3.up, Vector3.one, Vector3.zero, rebuiltRoom: true);
            Assert.That(ShadowRule.Elevation(overhead.Travel), Is.EqualTo(ShadowRule.RebuiltMaxElevation).Within(.05f));
            Assert.That(overhead.Strength, Is.EqualTo(ShadowRule.RebuiltMaxStrength).Within(1e-4f));

            // Explicit Table override (bsvr04 = 0.30) still wins
            var hut = ShadowRule.For("/map/bsvr/bsvr04/", horiz, Vector3.one, Vector3.zero, rebuiltRoom: true);
            Assert.That(hut.Strength, Is.EqualTo(.3f).Within(1e-4f));

            // 3D outdoor rooms (rebuiltRoom: false) keep MinElevation=38 and MaxStrength=0.58 unchanged
            var outdoor = ShadowRule.For("/map/bsil/bsil00/", horiz, Vector3.one, Vector3.zero, rebuiltRoom: false);
            Assert.That(ShadowRule.Elevation(outdoor.Travel), Is.EqualTo(ShadowRule.MinElevation).Within(.05f));
            Assert.That(outdoor.Strength, Is.EqualTo(ShadowRule.MaxStrength).Within(1e-4f));
        }

        [Test]
        public void Has3DFloorReceiverDistinguishesPropOnlyHybridMapsFromRealFloors()
        {
            ShadowSettings.ResetFloorCache();
            Assert.IsFalse(ShadowSettings.Has3DFloorReceiver(null));
            Assert.IsFalse(ShadowSettings.Has3DFloorReceiver(System.Array.Empty<ClassicLibrary.Part>()));

            var mapShader = Resources.Load<Shader>("ClassicMap");
            Assert.IsNotNull(mapShader);
            var goProp = new GameObject("prop");
            var goWall = new GameObject("wall");
            var goSky = new GameObject("sky");
            var goFloor = new GameObject("floor");
            var mProp = new Mesh { bounds = new Bounds(Vector3.zero, new Vector3(1, 1, 1)) };
            var mWall = new Mesh { bounds = new Bounds(Vector3.zero, new Vector3(10, 6, 0.2f)) }; // thin vertical wall (minXZ=2 < 10)
            var mFloor = new Mesh { bounds = new Bounds(Vector3.zero, new Vector3(10, 0.2f, 10)) };
            var matRecv = new Material(mapShader);
            var matNoRecv = new Material(mapShader);
            try
            {
                matRecv.SetFloat("_ShadowReceive", 1f);
                matNoRecv.SetFloat("_ShadowReceive", 0f);
                goProp.transform.localScale = Vector3.one * ClassicLibrary.MapScale; // 10x10x10 prop (<= PropSize 45)
                goWall.transform.localScale = Vector3.one * ClassicLibrary.MapScale; // 100x60x2 thin vertical wall
                goSky.transform.localScale = Vector3.one * ClassicLibrary.MapScale;  // 100x2x100 sky dome (DobjKind == 1)
                goFloor.transform.localScale = Vector3.one * ClassicLibrary.MapScale; // 100x2x100 horizontal floor

                var rProp = goProp.AddComponent<MeshRenderer>(); rProp.sharedMaterial = matRecv;
                var rWall = goWall.AddComponent<MeshRenderer>(); rWall.sharedMaterial = matRecv;
                var rSky = goSky.AddComponent<MeshRenderer>(); rSky.sharedMaterial = matRecv;
                var rFloor = goFloor.AddComponent<MeshRenderer>(); rFloor.sharedMaterial = matRecv;

                Assert.IsFalse(ShadowSettings.Has3DFloorReceiver(new[] { new ClassicLibrary.Part(rProp, mProp, default, 0, 0) }), "prop-only hybrid map has no 3D floor");
                Assert.IsFalse(ShadowSettings.Has3DFloorReceiver(new[] { new ClassicLibrary.Part(rWall, mWall, default, 1, 0) }), "thin vertical wall is not a 3D floor");
                var skyMeta = GltfExtras.Parse("{\"meshes\":[{\"extras\":{\"ffx_dobj_kind\":1}}]}").Meshes[0];
                Assert.IsFalse(ShadowSettings.Has3DFloorReceiver(new[] { new ClassicLibrary.Part(rSky, mFloor, skyMeta, 2, 0) }), "sky dome is never a 3D floor");

                rFloor.sharedMaterial = matNoRecv;
                Assert.IsFalse(ShadowSettings.Has3DFloorReceiver(new[] { new ClassicLibrary.Part(rFloor, mFloor, default, 3, 0) }), "non-receiving floor does not count");
                rFloor.sharedMaterial = matRecv;
                Assert.IsTrue(ShadowSettings.Has3DFloorReceiver(new[] { new ClassicLibrary.Part(rProp, mProp, default, 0, 0), new ClassicLibrary.Part(rFloor, mFloor, default, 3, 0) }), "large horizontal receiving mesh counts as 3D floor");
            }
            finally
            {
                ShadowSettings.ResetFloorCache();
                Object.DestroyImmediate(goProp);
                Object.DestroyImmediate(goWall);
                Object.DestroyImmediate(goSky);
                Object.DestroyImmediate(goFloor);
                Object.DestroyImmediate(mProp);
                Object.DestroyImmediate(mWall);
                Object.DestroyImmediate(mFloor);
                Object.DestroyImmediate(matRecv);
                Object.DestroyImmediate(matNoRecv);
            }
        }
            // ---- lane B401: grass and plant cards take and throw the room's shadow ------------------------------------

        private static Material MapMaterial(string shader, BlendMode src, BlendMode dst, bool depthWrite, bool alphaTest, float cut)
        {
            var m = new Material(Resources.Load<Shader>(shader));
            m.SetFloat("_SrcBlend", (float)src);
            m.SetFloat("_DstBlend", (float)dst);
            m.SetFloat("_ZWrite", depthWrite ? 1 : 0);
            m.SetFloat("_AlphaThreshold", cut);
            if (alphaTest) m.EnableKeyword("FFX_ALPHA_TEST");
            return m;
        }

        [Test]
        public void BlendedCutGrassCardsReceiveAndTheirFoliageCopyCasts()
        {
            // lane B401 (nagi00, owner): the Calm Lands tufts (material 14) are drawn blended over with a cut and the depth
            // write, like 2,108 materials in 276 maps; the rule kept only One/Zero, so they stayed lit in the chocobo's shadow
            LiveLook.ResetForTest(classic: false, pinned: false);
            var tuft = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true, true, .5f);
            try
            {
                ShadowSettings.Material(tuft, "map");
                Assert.That(tuft.GetFloat("_ShadowReceive"), Is.EqualTo(1), "a cut card takes the shadow");
                // lane B474: the cut card has the caster pass (an overhead deck of cards casts), but a part of cards
                // alone still never casts as a whole (HasMapShadowMaterial wants a solid surface)
                Assert.IsTrue(tuft.GetShaderPassEnabled("ShadowCaster"), "a cut card has the caster pass");
                Assert.IsTrue(ShadowSettings.PlantCasts(tuft), "the foliage copy of a cut card casts");
            }
            finally { Object.DestroyImmediate(tuft); }
        }

        [Test]
        public void GlowsFilmsAndUncutBlendsNeitherReceiveNorCast()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            var glow = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.One, true, true, .5f);
            var film = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, false, true, .5f);
            var uncut = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true, false, 0);
            var premul = MapMaterial("ClassicMap", BlendMode.One, BlendMode.OneMinusSrcAlpha, true, true, .5f);
            try
            {
                foreach (var m in new[] { glow, film, uncut, premul })
                {
                    ShadowSettings.Material(m, "map");
                    Assert.That(m.GetFloat("_ShadowReceive"), Is.EqualTo(0), $"{m.GetFloat("_SrcBlend")}/{m.GetFloat("_DstBlend")} zw {m.GetFloat("_ZWrite")}");
                    Assert.IsFalse(m.GetShaderPassEnabled("ShadowCaster"));
                    Assert.IsFalse(ShadowSettings.PlantCasts(m));
                }
            }
            finally
            {
                Object.DestroyImmediate(glow); Object.DestroyImmediate(film);
                Object.DestroyImmediate(uncut); Object.DestroyImmediate(premul);
            }
        }

        [Test]
        public void ClassicKeepsCutCardsUnshadowed()
        {
            var tuft = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true, true, .5f);
            try
            {
                LiveLook.ResetForTest(classic: true, pinned: true);
                ShadowSettings.Material(tuft, "map");
                Assert.That(tuft.GetFloat("_ShadowReceive"), Is.EqualTo(0), "--look=classic: untouched");
                Assert.IsFalse(ShadowSettings.PlantCasts(tuft));
            }
            finally { LiveLook.ResetForTest(classic: false, pinned: false); Object.DestroyImmediate(tuft); }
        }

        private static string[] FoliageShaders()
        {
            string look = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look"));
            var all = new System.Collections.Generic.List<string>();
            foreach (var dir in new[] { "Foliage", "Flora" })
                foreach (var f in Directory.GetFiles(Path.Combine(look, dir), "*.shader", SearchOption.AllDirectories))
                    if (!f.EndsWith("PathReliefBake.shader")) all.Add(f); // a texture bake, never drawn in the room
            return all.ToArray();
        }

        [Test]
        public void EveryFoliagePassTakesTheRoomsShadow()
        {
            // lane B401: every grass and plant kind receives: its forward pass compiles FFXU_SHADOWS and calls the map's
            // receive (directly, or through the classic Frag it wraps)
            var shaders = FoliageShaders();
            Assert.That(shaders.Length, Is.GreaterThanOrEqualTo(9), "Foliage + Flora shaders found");
            var pass = new Regex("\"LightMode\"\\s*=\\s*\"UniversalForward\"[\\s\\S]*?ENDHLSL", RegexOptions.CultureInvariant);
            foreach (var path in shaders)
            {
                string text = File.ReadAllText(path);
                var forward = pass.Match(text);
                Assert.IsTrue(forward.Success, Path.GetFileName(path) + ": a forward pass");
                StringAssert.Contains("multi_compile_fragment _ FFXU_SHADOWS", forward.Value, Path.GetFileName(path) + " compiles the shadow keyword");
                bool wrapsClassic = text.Contains("FoliageSurface.hlsl") || text.Contains("FloraMossSurface.hlsl") || text.Contains("FloraPathSurface.hlsl")
                    || text.Contains("FloraLakeSurface.hlsl");
                // lane B549: light that only the sun gives (the forest's sun shafts) takes the sun-only receive
                Assert.IsTrue(wrapsClassic || text.Contains("FfxuMapShadow(") || text.Contains("FfxuSunVisible("),
                    Path.GetFileName(path) + " applies the receive");
            }
        }

        [Test]
        public void PlantCardsReceiveUpAndCastFromBothFacesWithTheirSway()
        {
            // lane B401: a tuft card's own normal faced half its blades away from the sun, which the receive's facing
            // term left lit; one-sided cards cast from one face only; the caster stood still while the blades swayed
            string look = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Foliage"));
            string surface = File.ReadAllText(Path.Combine(look, "FoliageSurface.hlsl"));
            StringAssert.Contains("c.normal = float3(0, 1, 0);", surface);
            StringAssert.Contains("FfxuSunVisible(", surface);
            string map = File.ReadAllText(Path.Combine(look, "Resources", "FoliageMap.shader"));
            var caster = Regex.Match(map, "\"LightMode\"=\"ShadowCaster\"[\\s\\S]*?ENDHLSL");
            Assert.IsTrue(caster.Success);
            StringAssert.Contains("Cull Off", caster.Value);
            StringAssert.Contains("#pragma vertex FoliageVert", caster.Value);
        }

        [Test]
        public void NonAddBlendOpCutMaterialsNeitherReceiveNorCast()
        {
            // lane B401 review: subtractive / reverse-subtractive cut blends are darkening effects, not opaque-like
            // cut surfaces, so IsCutSurface must require BlendOp.Add
            LiveLook.ResetForTest(classic: false, pinned: false);
            var sub = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true, true, .5f);
            var revSub = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true, true, .5f);
            sub.SetFloat("_BlendOp", (float)BlendOp.Subtract);
            revSub.SetFloat("_BlendOp", (float)BlendOp.ReverseSubtract);
            try
            {
                foreach (var m in new[] { sub, revSub })
                {
                    ShadowSettings.Material(m, "map");
                    Assert.That(m.GetFloat("_ShadowReceive"), Is.EqualTo(0), $"BlendOp {m.GetFloat("_BlendOp")} must not receive");
                    Assert.IsFalse(m.GetShaderPassEnabled("ShadowCaster"));
                    Assert.IsFalse(ShadowSettings.PlantCasts(m));
                }
            }
            finally { Object.DestroyImmediate(sub); Object.DestroyImmediate(revSub); }
        }

        [Test]
        public void TwoSidedPlantCasterFlipsBackFacingNormalTowardLight()
        {
            // lane B401 review: FoliageMap's ShadowCaster is Cull Off, so half of a plant's cards have vertex normals
            // facing away from _LightDirection; URP's negative normal bias would push those vertices toward the sun
            // and cancel depth bias unless the normal is flipped toward _LightDirection first.
            string look = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Foliage"));
            string surface = File.ReadAllText(Path.Combine(look, "FoliageSurface.hlsl"));
            var caster = Regex.Match(surface, "#if FFXU_SHADOW_CASTER[\\s\\S]*?#else");
            Assert.IsTrue(caster.Success, "FoliageVert must have an FFXU_SHADOW_CASTER branch");
            StringAssert.Contains("_LightDirection", caster.Value, "two-sided caster must check normal against _LightDirection");
            StringAssert.DoesNotContain("FfxuShadowCasterClip(world, c.normal)", caster.Value, "must pass light-facing normal, not raw c.normal");
        }

        [Test]
        public void DrawPlantShadowsRespectsLegacySkySkinAndPropertyBlock()
        {
            // lane B401 review: DrawPlantShadows must honour --shadows-legacy-plants (even for solid plant submeshes
            // inside room-sized parts), skip sky domes and SkinnedMeshRenderers, and forward per-renderer property
            // blocks (UV scroll/morph/HiddenParts) without allocating per frame.
            string runtime = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Foliage", "FoliageRuntime.cs"));
            var draw = Regex.Match(runtime, @"private void DrawPlantShadows\(\)[\s\S]*?private void CountPlantShadows\(\)");
            Assert.IsTrue(draw.Success, "DrawPlantShadows method found");
            StringAssert.Contains("LegacyPlants", draw.Value, "--shadows-legacy-plants must stop DrawPlantShadows for solid plants too");
            StringAssert.Contains("IsSky", draw.Value, "sky domes must never cast plant shadows");
            StringAssert.Contains("HasBones", draw.Value, "bone-skinned renderers must not draw unskinned bind-pose shadows via RenderMesh");
            StringAssert.DoesNotContain("s.Skin != null", draw.Value, "morph-target-only SkinnedMeshRenderers (zero bones) must still cast");
            StringAssert.Contains("GetPropertyBlock", draw.Value, "per-renderer property blocks must be forwarded to RenderParams");

            Assert.IsTrue(FoliageRuntime.ShouldDrawPlantShadows(foliageOn: true, shadowsOn: true, classic: false, fallbackActive: false, legacyPlants: false));
            Assert.IsFalse(FoliageRuntime.ShouldDrawPlantShadows(foliageOn: true, shadowsOn: true, classic: false, fallbackActive: false, legacyPlants: true), "legacy flag suppresses standalone plant casters");
            Assert.IsFalse(FoliageRuntime.ShouldDrawPlantShadows(foliageOn: true, shadowsOn: true, classic: true, fallbackActive: false, legacyPlants: false), "Classic never draws plant shadows");
            Assert.IsFalse(FoliageRuntime.ShouldDrawPlantShadows(foliageOn: true, shadowsOn: true, classic: false, fallbackActive: true, legacyPlants: false), "B149 fallback suppresses standalone plant casters");
            Assert.IsFalse(FoliageRuntime.ShouldDrawPlantShadows(foliageOn: false, shadowsOn: true, classic: false, fallbackActive: false, legacyPlants: false), "Foliage Off suppresses standalone plant casters");

            Assert.IsTrue(FoliageRuntime.PartDrawsPlantShadowAlone(hasPlants: true, isSky: false, hasBones: false, ShadowCastingMode.Off, rendererActive: true));
            Assert.IsFalse(FoliageRuntime.PartDrawsPlantShadowAlone(hasPlants: true, isSky: true, hasBones: false, ShadowCastingMode.Off, rendererActive: true), "sky domes never cast");
            Assert.IsFalse(FoliageRuntime.PartDrawsPlantShadowAlone(hasPlants: true, isSky: false, hasBones: true, ShadowCastingMode.Off, rendererActive: true), "bone-skinned renderers never draw unskinned RenderMesh");
            Assert.IsFalse(FoliageRuntime.PartDrawsPlantShadowAlone(hasPlants: true, isSky: false, hasBones: false, ShadowCastingMode.On, rendererActive: true), "prop-sized parts already casting are not doubled");
            Assert.IsFalse(FoliageRuntime.PartDrawsPlantShadowAlone(hasPlants: true, isSky: false, hasBones: false, ShadowCastingMode.Off, rendererActive: false), "hidden parts never cast");
        }

        [Test]
        public void MorphTargetOnlySkinnedPlantStillCastsAlone()
        {
            // lane B401 review: glTFast creates a SkinnedMeshRenderer with zero bones for any map mesh with morph
            // targets (4/6 tuft parts in nagi00, 99/111 plant submeshes in mihn04). Only genuinely bone-skinned
            // renderers must be skipped; morph-only plants must still cast through DrawPlantShadows.
            string runtime = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Foliage", "FoliageRuntime.cs"));
            var draw = Regex.Match(runtime, @"private void DrawPlantShadows\(\)[\s\S]*?private void CountPlantShadows\(\)");
            Assert.IsTrue(draw.Success);
            StringAssert.DoesNotContain("s.Skin != null", draw.Value, "morph-only SkinnedMeshRenderers (zero bones) must still cast");
            var count = Regex.Match(runtime, @"private void CountPlantShadows\(\)[\s\S]*?private readonly Dictionary");
            Assert.IsTrue(count.Success);
            StringAssert.DoesNotContain("s.Skin == null", count.Value, "CountPlantShadows must match DrawPlantShadows on morph-only SkinnedMeshRenderers");

            var go = new GameObject("MorphPlant");
            var bone = new GameObject("Bone");
            var mesh = new Mesh();
            mesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.AddBlendShapeFrame("sway", 100f, new[] { Vector3.zero, new Vector3(0.1f, 0f, 0f), Vector3.zero }, null, null);
            try
            {
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                Assert.IsFalse(FoliageRuntime.HasBoneSkinning(smr, mesh), "morph-only SkinnedMeshRenderer has no bones");

                smr.bones = new[] { bone.transform };
                Assert.IsTrue(FoliageRuntime.HasBoneSkinning(smr, mesh), "bone-skinned SkinnedMeshRenderer is detected");
            }
            finally
            {
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(bone);
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void FarSkyAndEmissiveCutMaterialsNeitherReceiveNorCast()
        {
            // lane B401 review: across 224 3D maps, 132 blended+cut+depth-writing materials are far/sky-class
            // (dobjKind == 1, ClassicMaterials.RenderQueue 2600..3099) or postTransparent (>= 3790), and 20 are
            // self-lit emissive billboards/lights (_Emissiveness >= 0.5 in znkd03/07/08/09/14). None of those
            // should take room shadows or cast plant shadows, while normal room cut surfaces (queue 3100..3599) still do.
            LiveLook.ResetForTest(classic: false, pinned: false);
            var farSky = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true, true, .5f);
            var postCut = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true, true, .5f);
            var neon = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true, true, .5f);
            var roomTuft = MapMaterial("ClassicMap", BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true, true, .5f);
            farSky.renderQueue = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(0, dobjKind: 1), layer: false, post: false, blend: true);
            postCut.renderQueue = ClassicMaterials.RenderQueue(0, layer: false, post: true, blend: true);
            neon.renderQueue = ClassicMaterials.RenderQueue(0, layer: false, post: false, blend: true);
            neon.SetVector("_Emissiveness", new Vector4(.52f, .52f, .52f, 1f));
            roomTuft.renderQueue = ClassicMaterials.RenderQueue(0, layer: false, post: false, blend: true);
            try
            {
                foreach (var m in new[] { farSky, postCut, neon })
                {
                    ShadowSettings.Material(m, "map");
                    Assert.That(m.GetFloat("_ShadowReceive"), Is.EqualTo(0), $"queue={m.renderQueue} em={m.GetVector("_Emissiveness")} must not receive");
                    Assert.IsFalse(m.GetShaderPassEnabled("ShadowCaster"));
                    Assert.IsFalse(ShadowSettings.PlantCasts(m));
                }
                ShadowSettings.Material(roomTuft, "map");
                Assert.That(roomTuft.GetFloat("_ShadowReceive"), Is.EqualTo(1), "normal room cut tuft still receives");
                Assert.IsTrue(ShadowSettings.PlantCasts(roomTuft), "normal room cut tuft still casts");
            }
            finally
            {
                Object.DestroyImmediate(farSky);
                Object.DestroyImmediate(postCut);
                Object.DestroyImmediate(neon);
                Object.DestroyImmediate(roomTuft);
            }
        }
    }
}
