using FFXU.Runtime;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Underwater;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lanes R8 and B93: the underwater look's switch, what counts as the game's overlay (listed, and by kind), the
    /// clear battle numbers, and the swim ripple's tint.
    /// </summary>
    public sealed class UnderwaterTests
    {
        [TestCase("off", UnderwaterLook.Off)]
        [TestCase("classic", UnderwaterLook.Off)]
        [TestCase("false", UnderwaterLook.Off)]
        [TestCase("on", UnderwaterLook.On)]
        [TestCase("true", UnderwaterLook.On)]
        [TestCase("clear", UnderwaterLook.On)]
        [TestCase("atmospheric", UnderwaterLook.Atmospheric)]
        public void TheFlagParses(string arg, UnderwaterLook expected) => Assert.AreEqual(expected, UnderwaterRuntime.Parse(arg));

        [TestCase(null)]
        [TestCase("")]
        [TestCase("maybe")]
        public void AnUnknownFlagLeavesTheSetting(string arg) => Assert.IsNull(UnderwaterRuntime.Parse(arg));

        [Test]
        public void TheLookIsOffByDefault() => Assert.AreEqual(UnderwaterLook.Off, new UserSettings().Underwater);

        [Test]
        public void OldSettingsFileDefaultsToOffOnceAndPicksStay()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ffxu-underwater-test-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string path = System.IO.Path.Combine(dir, "settings.json");

                // An older settings.json written before UnderwaterVersion existed holds the old default On (Clear):
                // JsonUtility writes every field. It gets the new default Off once on load (the owner, 2026-12-15).
                System.IO.File.WriteAllText(path, "{\"FrameLimit\":60,\"Underwater\":1}");
                var loaded = UserSettings.Load(dir);
                Assert.That(loaded.Underwater, Is.EqualTo(UnderwaterLook.Off), "old settings file gets the new default Off");
                Assert.That(loaded.UnderwaterVersion, Is.EqualTo(1));

                // Atmospheric was a real pick and stays across the migration.
                System.IO.File.WriteAllText(path, "{\"FrameLimit\":60,\"Underwater\":2}");
                var atmospheric = UserSettings.Load(dir);
                Assert.That(atmospheric.Underwater, Is.EqualTo(UnderwaterLook.Atmospheric), "a player's Atmospheric stays");
                Assert.That(atmospheric.UnderwaterVersion, Is.EqualTo(1));

                // A file saved after the change (version 1) keeps On: it was the player's own pick.
                System.IO.File.WriteAllText(path, "{\"FrameLimit\":60,\"Underwater\":1,\"UnderwaterVersion\":1}");
                var pickedOn = UserSettings.Load(dir);
                Assert.That(pickedOn.Underwater, Is.EqualTo(UnderwaterLook.On), "On picked after the change stays");
                Assert.That(pickedOn.UnderwaterVersion, Is.EqualTo(1));

                // A player's own Off survives a save and reload.
                loaded.Underwater = UnderwaterLook.Off;
                loaded.Save(dir);
                var keptOff = UserSettings.Load(dir);
                Assert.That(keptOff.Underwater, Is.EqualTo(UnderwaterLook.Off));
                Assert.That(keptOff.UnderwaterVersion, Is.EqualTo(1));
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        [Test]
        public void TheSettingSurvivesASave()
        {
            var settings = new UserSettings { Underwater = UnderwaterLook.Off };
            var back = JsonUtility.FromJson<UserSettings>(JsonUtility.ToJson(settings));
            Assert.AreEqual(UnderwaterLook.Off, back.Underwater);
        }

        [TestCase("cdsp00_a-fp0", true)]
        [TestCase("cdsp00_a-fp1", true)]
        [TestCase("bjyt02-fp22", true)]
        [TestCase("bsil03_a-fp1", true)]
        [TestCase("mtgz07_a-fp0", true)]
        [TestCase("stbv00_a-fp4", true)]
        [TestCase("slik11-fp1", false)] // a field map's: found by kind under the game's flags, never wets a dry room
        [TestCase("bjyt02-fp23", false)] // Baaj's other effects (bubbles, light) stay the game's
        [TestCase("cdsp00_a-fp2", false)]
        [TestCase("magic-0176", false)]  // the Sahagin's own effect
        [TestCase(null, false)]
        public void OnlyTheListedOverlaysAreLeftOut(string id, bool overlay) => Assert.AreEqual(overlay, UnderwaterSense.IsOverlay(id));

        // lane B93: the overlay by what it is
        [TestCase("slik11-fp1", 0, 1f, true, true)]       // Echuilles' murk: a map effect over the whole view, in a wet battle
        [TestCase("slik11-fp0", 0, 1f, true, true)]       // and its light
        [TestCase("lchb08-fp3", 0, .5f, true, true)]      // Luca's Sahagin Chief light sheet, half the view
        [TestCase("genk09-fp3", 0, 1f, false, false)]     // the same sheet with the flags dry: the game's own
        [TestCase("slik11-fp1", 1, 1f, true, false)]      // the DTT pass is not the overlay's
        [TestCase("slik11-fp1", 0, .2f, true, false)]     // a small draw: bubbles, motes
        [TestCase("magic-0121", 0, 1f, true, false)]      // a spell covering the view is a spell
        [TestCase(null, 0, 1f, true, false)]
        public void TheOverlayIsFoundByKind(string id, int pass, float area, bool wet, bool overlay) =>
            Assert.AreEqual(overlay, UnderwaterSense.ByKind(id, pass, area, wet));

        [TestCase("slik11-fp0", true)]
        [TestCase("cdsp00_a-fp12", true)]
        [TestCase("magic-0176", false)]
        [TestCase("slik11-fpx", false)]
        [TestCase("-fp1", false)]
        [TestCase("slik11-fp", false)]
        public void AMapEffectIdIsLevelFpN(string id, bool map) => Assert.AreEqual(map, UnderwaterSense.IsMapEffect(id));

        [Test]
        public void AFoundOverlayIsKeptForItsRoomOnly()
        {
            var sense = new UnderwaterSense();
            Assert.IsFalse(sense.Found("/map/slik/slik11/", "slik11-fp1"));
            sense.Note("/map/slik/slik11/", "slik11-fp1", 1f, 240, "a/12800.dds");
            Assert.IsTrue(sense.Found("/map/slik/slik11/", "slik11-fp1"), "kept while it fades or turns away");
            Assert.IsFalse(sense.Found("/map/slik/slik11/", "slik11-fp2"));
            Assert.IsFalse(sense.Found("/map/bsil/bsil00/", "slik11-fp1"), "a new room forgets it");
            Assert.IsFalse(sense.Found("/map/slik/slik11/", "slik11-fp1"), "and coming back finds it again");
        }

        [Test]
        public void TheSettingCyclesClearAtmosphericOff()
        {
            Assert.AreEqual(UnderwaterLook.Atmospheric, UnderwaterRuntime.Next(UnderwaterLook.On, 1));
            Assert.AreEqual(UnderwaterLook.Off, UnderwaterRuntime.Next(UnderwaterLook.Atmospheric, 1));
            Assert.AreEqual(UnderwaterLook.On, UnderwaterRuntime.Next(UnderwaterLook.Off, 1));
            Assert.AreEqual(UnderwaterLook.Off, UnderwaterRuntime.Next(UnderwaterLook.On, -1));
            Assert.AreEqual("Clear", UnderwaterRuntime.Name(UnderwaterLook.On));
            Assert.AreEqual("Off (the game's)", UnderwaterRuntime.Name(UnderwaterLook.Off));
            Assert.AreEqual(UnderwaterPreset.Clear, UnderwaterRuntime.PresetOf(UnderwaterLook.On));
            Assert.AreEqual(UnderwaterPreset.Atmospheric, UnderwaterRuntime.PresetOf(UnderwaterLook.Atmospheric));
        }

        [Test]
        public void AnOldSettingsFileKeepsItsMeaning()
        {
            // R8 saved Off as 0 and On as 1: On is now Clear
            var back = JsonUtility.FromJson<UserSettings>("{\"Underwater\":1}");
            Assert.AreEqual(UnderwaterLook.On, back.Underwater);
            var off = JsonUtility.FromJson<UserSettings>("{\"Underwater\":0}");
            Assert.AreEqual(UnderwaterLook.Off, off.Underwater);
            var atmos = JsonUtility.FromJson<UserSettings>(JsonUtility.ToJson(new UserSettings { Underwater = UnderwaterLook.Atmospheric }));
            Assert.AreEqual(UnderwaterLook.Atmospheric, atmos.Underwater);

            // Pre-R8 file (no Underwater key) gets the migrated default (Off, the game's — the owner, 2026-12-15), and
            // out-of-range values clamp to Off
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ffxu-uw-test-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string path = System.IO.Path.Combine(dir, "settings.json");
                System.IO.File.WriteAllText(path, "{}");
                Assert.AreEqual(UnderwaterLook.Off, UserSettings.Load(dir).Underwater, "pre-R8 file defaults to Off");

                System.IO.File.WriteAllText(path, "{\"Underwater\":99}");
                Assert.AreEqual(UnderwaterLook.Off, UserSettings.Load(dir).Underwater, "out-of-range value clamps to Off");

                var saved = new UserSettings { Underwater = UnderwaterLook.Atmospheric };
                saved.Save(dir);
                Assert.AreEqual(UnderwaterLook.Atmospheric, UserSettings.Load(dir).Underwater, "saved Atmospheric round-trips");
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }

        [Test]
        public void ABattleStaysClear()
        {
            foreach (var preset in new[] { UnderwaterPreset.Clear, UnderwaterPreset.Atmospheric })
            {
                var p = UnderwaterParams.For(preset, battle: true);
                // the battle camera sits 15-40 m from the fighters: no fog within 30 m, and never the whole water colour
                Assert.GreaterOrEqual(p.FogStart, 300f, preset + ": no fog within the battle's distance");
                Assert.Less(p.FogAmount, 1f, preset + ": the far water never fully takes the picture");
                Assert.AreEqual(0f, p.WobbleAmplitude, preset + ": a battle is never bent (outlines, numbers, UI)");
                Assert.Greater(p.Grade.r, .85f, preset + ": a light tint, not a dark wash");
                Assert.Less(p.ShaftStrength, UnderwaterParams.Default.ShaftStrength, preset + ": subtle shafts");
                Assert.Less(p.CausticStrength, UnderwaterParams.Default.CausticStrength, preset + ": soft caustics");
                Assert.Greater(p.FogColour.g + p.FogColour.b, UnderwaterParams.Default.FogColour.g + UnderwaterParams.Default.FogColour.b,
                    preset + ": a lighter water than R8's");
            }
            var r8 = UnderwaterParams.For(UnderwaterPreset.R8, battle: true);
            Assert.AreEqual(UnderwaterParams.Default.FogStart, r8.FogStart, "R8 is the look as it landed");
            Assert.AreEqual(UnderwaterParams.Default.WobbleAmplitude, r8.WobbleAmplitude);
        }

        [Test]
        public void TheFieldBendsOnlyFarWaterAndOnlyWhenAtmospheric()
        {
            Assert.AreEqual(0f, UnderwaterParams.For(UnderwaterPreset.Clear, battle: false).WobbleAmplitude);
            var a = UnderwaterParams.For(UnderwaterPreset.Atmospheric, battle: false);
            Assert.Greater(a.WobbleAmplitude, 0f);
            Assert.GreaterOrEqual(a.WobbleStart, 200f, "the near field (the party, the outlines) is never bent");
        }

        [Test]
        public void TheSwimRippleIsAWhiteGridWithNoAlpha()
        {
            Assert.IsTrue(UnderwaterSense.IsSwimTint(new Color(1, 1, 1, 0)));
            Assert.IsFalse(UnderwaterSense.IsSwimTint(new Color(1, 1, 1, .5f)), "a grid that fades is a transition, not the swim");
            Assert.IsFalse(UnderwaterSense.IsSwimTint(new Color(1, .6f, .3f, 0)), "a warm tint (heat haze) is not water");
        }

        [Test]
        public void AHiddenGridIsNotTheSwim()
        {
            var frame = new EffectDrawView.Frame { DistortionVertices = 81 };
            for (int i = 0; i < 81; i++) frame.DistortionColours[i] = new Color(1, 1, 1, 0);
            Assert.IsTrue(UnderwaterSense.IsSwimGrid(true, frame));
            Assert.IsFalse(UnderwaterSense.IsSwimGrid(false, frame));
            frame.DistortionVertices = 0;
            Assert.IsFalse(UnderwaterSense.IsSwimGrid(true, frame));
        }

        [Test]
        public void TheAbsorptionTakesRedFirstAndBlueLast()
        {
            var p = UnderwaterParams.Default;
            Assert.Greater(p.Absorb.x, p.Absorb.y);
            Assert.Greater(p.Absorb.y, p.Absorb.z);
            Assert.GreaterOrEqual(p.FogStart, 60f, "the first 6 m stay clear so near fighters keep their warmth");
            Assert.That(p.LightDirection.y, Is.LessThan(-.5f), "the light comes down from the surface");
        }

        private static byte[] Header(byte water, ushort header = 68)
        {
            var b = new byte[header];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'V';
            b[4] = 3; b[6] = (byte)header; b[50] = water;
            return b;
        }

        [Test]
        public void TheWaterByteNeedsItsMark()
        {
            Assert.AreEqual(-1, BattleView.WaterOf(Header(0), 68), "0: a library from before byte 50");
            Assert.AreEqual(0, BattleView.WaterOf(Header(0x80), 68));
            Assert.AreEqual(BattleView.WaterBattle | BattleView.WaterMap, BattleView.WaterOf(Header(0x89), 68));
            Assert.AreEqual(-1, BattleView.WaterOf(Header(0x81), 40), "too short");
            var b = Header(0x81); b[0] = 0;
            Assert.AreEqual(-1, BattleView.WaterOf(b, 68), "not a view");
        }

        [Test]
        public void TheGamesFlagsDecide()
        {
            Assert.AreEqual("battle", UnderwaterSense.FromFlags(BattleView.WaterBattle, battle: true, drawn: false));
            Assert.AreEqual("", UnderwaterSense.FromFlags(BattleView.WaterField, battle: true, drawn: true), "a fight on land after a swim");
            Assert.AreEqual("field", UnderwaterSense.FromFlags(BattleView.WaterField | BattleView.WaterEvent, battle: false, drawn: true));
            Assert.AreEqual("", UnderwaterSense.FromFlags(BattleView.WaterBattle, battle: false, drawn: true), "a stale battle flag");
            Assert.AreEqual("", UnderwaterSense.FromFlags(BattleView.WaterMap, battle: false, drawn: true), "the map's byte alone (the camera may be above the water)");
            Assert.AreEqual("", UnderwaterSense.FromFlags(0, battle: false, drawn: true));
            Assert.AreEqual("", UnderwaterSense.FromFlags(-1, battle: false, drawn: true), "no flags: the fallback decides");
        }

        [Test]
        public void TheListCoversWhatTheFlagsMissAndTheGridNeverDoesWithFlags()
        {
            Assert.AreEqual("field", UnderwaterSense.Decide(BattleView.WaterField, false, overlayShown: true, swimGrid: true, grid: true));
            Assert.AreEqual("overlay", UnderwaterSense.Decide(0, false, overlayShown: true, swimGrid: false, grid: false), "Baaj: flags dry, overlay drawn");
            Assert.AreEqual("", UnderwaterSense.Decide(0, false, overlayShown: false, swimGrid: true, grid: true), "a hot room's haze with the flags there");
            Assert.AreEqual("swim", UnderwaterSense.Decide(-1, false, overlayShown: false, swimGrid: true, grid: true), "an older library");
            Assert.AreEqual("battle", UnderwaterSense.Decide(BattleView.WaterBattle, true, overlayShown: false, swimGrid: false, grid: false));
        }

        // lane B93, the owner (2026-12-06): Kilika's inn (map 152, ptkl14) and tavern showed the look. The probe read the
        // field's flags wet there (bits 14: field, event, map), the same as Via Purifico's real water, with nothing of
        // the game's under water drawn (no grid, no overlay)
        private const int KilikaInnBits = BattleView.WaterField | BattleView.WaterEvent | BattleView.WaterMap;

        [Test]
        public void ADryRoomWithWetFlagsStaysDry()
        {
            Assert.AreEqual("", UnderwaterSense.Decide(KilikaInnBits, false, overlayShown: false, swimGrid: false, grid: false),
                "Kilika's inn: the flags alone, nothing drawn");
            Assert.AreEqual("", UnderwaterSense.FromFlags(KilikaInnBits, battle: false, drawn: false));
        }

        [Test]
        public void ARoomOfOnly2DLayersKeepsItsOwnBigEffect()
        {
            // Kilika's tavern (map 151, ptkl08): bits 14, its own ptkl08-fp0 over half the view; never looked for by kind
            Assert.IsFalse(UnderwaterSense.WetForKind(KilikaInnBits, battle: false, flatRoom: true, grid: false));
            Assert.IsFalse(UnderwaterSense.WetForKind(KilikaInnBits, battle: false, flatRoom: true, grid: true));
            // A dry 3D room with wet flags but no swim grid must also skip the kind search (no self-triggering)
            Assert.IsFalse(UnderwaterSense.WetForKind(KilikaInnBits, battle: false, flatRoom: false, grid: false));
            // Via Purifico's field (a 3D map, the same bits, with its swim grid drawn): its murk is looked for
            Assert.IsTrue(UnderwaterSense.WetForKind(KilikaInnBits, battle: false, flatRoom: false, grid: true));
            // a battle over a 2D room still counts its own flag without needing a grid
            Assert.IsTrue(UnderwaterSense.WetForKind(BattleView.WaterBattle, battle: true, flatRoom: true, grid: false));
            Assert.IsFalse(UnderwaterSense.WetForKind(0, battle: false, flatRoom: false, grid: true));
        }

        [Test]
        public void HoldClearsOnRoomOrBattleTransitionAndNeverWets2DRooms()
        {
            var sense = new UnderwaterSense();
            // Underwater battle at t = 10.0
            sense.TickAt("/map/slik/slik11/", battle: true, BattleView.WaterBattle, listedOverlay: false, flatRoom: false, grid: false, swimGrid: false, now: 10.0);
            Assert.IsTrue(sense.Under);
            Assert.AreEqual("battle", sense.Why);

            // Missing update in the SAME battle holds for <= Hold
            sense.TickAt("/map/slik/slik11/", battle: true, 0, listedOverlay: false, flatRoom: false, grid: false, swimGrid: false, now: 10.1);
            Assert.IsTrue(sense.Under, "same room/battle holds briefly across a missing sign");

            // Leaving the battle to a dry room 0.05s later clears Hold immediately on frame 0
            sense.TickAt("/map/slik/slik04/", battle: false, 0, listedOverlay: false, flatRoom: false, grid: false, swimGrid: false, now: 10.15);
            Assert.IsFalse(sense.Under, "a new dry room must not inherit Hold from the underwater battle");
            Assert.AreEqual("", sense.Why);
            Assert.IsFalse(sense.WetByFlags);

            // Transitioning from wet field (Via Purifico) to 2D Kilika tavern with bits 14 stays dry immediately
            sense.TickAt("/map/stbv/stbv00/", battle: false, KilikaInnBits, listedOverlay: false, flatRoom: false, grid: true, swimGrid: false, now: 20.0);
            Assert.IsTrue(sense.Under);
            sense.TickAt("/map/ptkl/ptkl08/", battle: false, KilikaInnBits, listedOverlay: false, flatRoom: true, grid: false, swimGrid: false, now: 20.05);
            Assert.IsFalse(sense.Under);
            Assert.IsFalse(sense.WetByFlags);
        }

        [Test]
        public void TheFieldIsWetWithTheGamesGridOrItsOverlay()
        {
            // Via Purifico's field (stbv00): the same bits, its grid tinted blue (0.89, 1.21, 1.50) and its murk
            Assert.AreEqual("field", UnderwaterSense.Decide(KilikaInnBits, false, overlayShown: false, swimGrid: false, grid: true),
                "the grid drawn, whatever its tint");
            Assert.AreEqual("field", UnderwaterSense.Decide(KilikaInnBits, false, overlayShown: true, swimGrid: false, grid: false),
                "an overlay drawn without the grid");
            // a battle's flag needs nothing drawn: the formation says so
            Assert.AreEqual("battle", UnderwaterSense.Decide(BattleView.WaterBattle | KilikaInnBits, true, false, false, false));
        }

        private static (EffectDrawView.Frame Frame, EffectDrawView.Draw Draw) QuadDraw(
            params (float x0, float y0, float x1, float y1, float z)[] quads)
        {
            int v = quads.Length * 4, idx = quads.Length * 6;
            var frame = new EffectDrawView.Frame { VertexCount = v, IndexCount = idx };
            EffectDrawView.Grow(ref frame.Positions, v);
            EffectDrawView.Grow(ref frame.Colours, v);
            EffectDrawView.Grow(ref frame.Indices, idx);
            for (int i = 0; i < quads.Length; i++)
            {
                var (x0, y0, x1, y1, z) = quads[i];
                int bv = i * 4, bi = i * 6;
                // clip-space identity maps [-1, 1] x [-1, 1] directly to viewport [0, 1] x [0, 1] when w = 1
                frame.Positions[bv + 0] = new Vector3(x0 * 2f - 1f, y0 * 2f - 1f, z);
                frame.Positions[bv + 1] = new Vector3(x1 * 2f - 1f, y0 * 2f - 1f, z);
                frame.Positions[bv + 2] = new Vector3(x1 * 2f - 1f, y1 * 2f - 1f, z);
                frame.Positions[bv + 3] = new Vector3(x0 * 2f - 1f, y1 * 2f - 1f, z);
                for (int c = 0; c < 4; c++) frame.Colours[bv + c] = Color.white;
                frame.Indices[bi + 0] = bv + 0; frame.Indices[bi + 1] = bv + 1; frame.Indices[bi + 2] = bv + 2;
                frame.Indices[bi + 3] = bv + 0; frame.Indices[bi + 4] = bv + 2; frame.Indices[bi + 5] = bv + 3;
            }
            var draw = new EffectDrawView.Draw { Pass = EffectDrawView.PassMain, First = 0, Vertices = v, IndexFirst = 0, IndexCount = idx };
            return (frame, draw);
        }

        [Test]
        public void ViewShareMeasuresSummedTriangleAreaNotBoundingBox()
        {
            var id = Matrix4x4.identity;
            // full-screen overlay sheet
            var (fullFrame, fullDraw) = QuadDraw((0f, 0f, 1f, 1f, 0f));
            Assert.AreEqual(1f, EffectDrawView.ViewShare(fullFrame, fullDraw, id), 1e-4f);

            // half-screen light sheet (like lchb08-fp2..4)
            var (halfFrame, halfDraw) = QuadDraw((0f, 0f, 0.5f, 1f, 0f));
            Assert.AreEqual(0.5f, EffectDrawView.ViewShare(halfFrame, halfDraw, id), 1e-4f);

            // oversized sheet extending past the viewport edges: clipped to [0, 1] x [0, 1]
            var (overFrame, overDraw) = QuadDraw((-0.5f, -0.5f, 1.5f, 1.5f, 0f));
            Assert.AreEqual(1f, EffectDrawView.ViewShare(overFrame, overDraw, id), 1e-4f);

            // 100 small scattered bubbles spanning the whole screen: bounding box is ~1.0, actual triangle area is 0.04
            var bubbles = new (float, float, float, float, float)[100];
            for (int r = 0; r < 10; r++)
                for (int c = 0; c < 10; c++)
                {
                    float x = c * 0.1f + 0.01f, y = r * 0.1f + 0.01f;
                    bubbles[r * 10 + c] = (x, y, x + 0.02f, y + 0.02f, 0f);
                }
            var (bubbleFrame, bubbleDraw) = QuadDraw(bubbles);
            float bubbleArea = EffectDrawView.ViewShare(bubbleFrame, bubbleDraw, id);
            Assert.AreEqual(0.04f, bubbleArea, 1e-3f, "scattered small quads must not use bounding-box area");
            Assert.IsFalse(UnderwaterSense.ByKind("stbv00-fp0", EffectDrawView.PassMain, bubbleArea, wet: true));

            // line-list draw spans the whole screen but has zero area
            var lineDraw = fullDraw;
            lineDraw.LineList = true;
            Assert.AreEqual(0f, EffectDrawView.ViewShare(fullFrame, lineDraw, id));
        }

        [Test]
        public void ViewShareMatchesUnityCameraAndClipsBehindCamera()
        {
            var go = new GameObject("uw-test-cam");
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.transform.position = Vector3.zero;
                cam.transform.rotation = Quaternion.identity;
                cam.fieldOfView = 90f;
                cam.aspect = 1f;
                cam.nearClipPlane = 0.5f;
                cam.farClipPlane = 1000f;
                var vp = cam.projectionMatrix * cam.worldToCameraMatrix;

                // At z = 10 with 90 deg FOV and aspect 1, visible range is x, y in [-10, 10]
                var frame = new EffectDrawView.Frame { VertexCount = 4, IndexCount = 6 };
                EffectDrawView.Grow(ref frame.Positions, 4);
                EffectDrawView.Grow(ref frame.Colours, 4);
                EffectDrawView.Grow(ref frame.Indices, 6);
                frame.Positions[0] = new Vector3(-10, -10, 10);
                frame.Positions[1] = new Vector3(10, -10, 10);
                frame.Positions[2] = new Vector3(10, 10, 10);
                frame.Positions[3] = new Vector3(-10, 10, 10);
                for (int i = 0; i < 4; i++) frame.Colours[i] = Color.white;
                frame.Indices[0] = 0; frame.Indices[1] = 1; frame.Indices[2] = 2;
                frame.Indices[3] = 0; frame.Indices[4] = 2; frame.Indices[5] = 3;
                var draw = new EffectDrawView.Draw { Pass = EffectDrawView.PassMain, First = 0, Vertices = 4, IndexFirst = 0, IndexCount = 6 };
                Assert.AreEqual(1f, EffectDrawView.ViewShare(frame, draw, vp), 1e-3f);

                // Sheet passing behind the camera (z = -5 on bottom edge, z = 10 on top edge) still covers half+ of view
                frame.Positions[0] = new Vector3(-20, -10, -5);
                frame.Positions[1] = new Vector3(20, -10, -5);
                frame.Positions[2] = new Vector3(20, 10, 10);
                frame.Positions[3] = new Vector3(-20, 10, 10);
                Assert.Greater(EffectDrawView.ViewShare(frame, draw, vp), 0.5f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ViewShareClipsAtTheNearPlaneNotTheEye()
        {
            // lane B163: lchb13's light shafts pass between 0.5 and 1 in front of the camera; at the game's near plane
            // (1) the camera draws none of a sheet at 0.75, so the share is 0 there and the whole view at 0.5
            var go = new GameObject("uw-near-cam");
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                cam.fieldOfView = 90f;
                cam.aspect = 1f;
                cam.farClipPlane = 1000f;
                var frame = new EffectDrawView.Frame { VertexCount = 4, IndexCount = 6 };
                EffectDrawView.Grow(ref frame.Positions, 4);
                EffectDrawView.Grow(ref frame.Colours, 4);
                EffectDrawView.Grow(ref frame.Indices, 6);
                frame.Positions[0] = new Vector3(-5, -5, .75f);
                frame.Positions[1] = new Vector3(5, -5, .75f);
                frame.Positions[2] = new Vector3(5, 5, .75f);
                frame.Positions[3] = new Vector3(-5, 5, .75f);
                for (int i = 0; i < 4; i++) frame.Colours[i] = Color.white;
                frame.Indices[0] = 0; frame.Indices[1] = 1; frame.Indices[2] = 2;
                frame.Indices[3] = 0; frame.Indices[4] = 2; frame.Indices[5] = 3;
                var draw = new EffectDrawView.Draw { Pass = EffectDrawView.PassMain, First = 0, Vertices = 4, IndexFirst = 0, IndexCount = 6 };

                cam.nearClipPlane = .5f;
                Assert.AreEqual(1f, EffectDrawView.ViewShare(frame, draw, cam.projectionMatrix * cam.worldToCameraMatrix), 1e-3f);
                cam.nearClipPlane = 1f;
                Assert.AreEqual(0f, EffectDrawView.ViewShare(frame, draw, cam.projectionMatrix * cam.worldToCameraMatrix), 1e-4f);

                // a floor sheet from 0.5 to 3 in front: at near 1 only its part beyond 1 counts
                frame.Positions[0] = new Vector3(-10, -.5f, .5f);
                frame.Positions[1] = new Vector3(10, -.5f, .5f);
                frame.Positions[2] = new Vector3(10, -.5f, 3);
                frame.Positions[3] = new Vector3(-10, -.5f, 3);
                var vp = cam.projectionMatrix * cam.worldToCameraMatrix;
                float share = EffectDrawView.ViewShare(frame, draw, vp);
                // viewport y = (1 + y / z) / 2: the floor at y = -0.5 fills 0.25..5/12 from z = 1 to 3, and 0..5/12 from 0.5
                Assert.AreEqual(5f / 12 - .25f, share, 2e-3f);
                cam.nearClipPlane = .5f;
                Assert.AreEqual(5f / 12, EffectDrawView.ViewShare(frame, draw, cam.projectionMatrix * cam.worldToCameraMatrix), 2e-3f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(1f, true, 1f)]
        [TestCase(2f, true, 2f)]
        [TestCase(-1f, true, 1f)]
        [TestCase(0f, true, 1f)]
        [TestCase(float.NaN, true, 1f)]
        [TestCase(.001f, true, StateView3D.OwnModeNear)]
        [TestCase(1000f, true, 100f)]
        [TestCase(1f, false, 1f)] // B503: own modes draw with the scene's near too, never a fixed 0.5
        [TestCase(-1f, false, 1f)]
        public void TheGameCameraDrawsWithTheGamesNearPlane(float gameNear, bool gameCamera, float expected) =>
            Assert.AreEqual(expected, StateView3D.NearFor(gameNear, gameCamera), 1e-6f);

        // lane B381, the owner (build 176, bjyt02): "underwater look in remastered still looks wrong", "we have like
        // caustics playing over above-water stuff". Baaj's flags read dry; the listed overlay wets the room; the room's
        // water surface is at y 121.3 while the platform the player stands on is at about 197
        [Test]
        public void OnlyAnOverlayRoomIsHeldBelowItsSurface()
        {
            Assert.IsTrue(UnderwaterSense.GatesBySurface("overlay", 121.3f), "Baaj's platform above the pool");
            Assert.IsFalse(UnderwaterSense.GatesBySurface("overlay", null), "no surface found: the whole view, as before");
            Assert.IsFalse(UnderwaterSense.GatesBySurface("field", -4f), "bjyt08: all under water, a surface below the floor");
            Assert.IsFalse(UnderwaterSense.GatesBySurface("battle", 10f), "a battle under water");
            Assert.IsFalse(UnderwaterSense.GatesBySurface("swim", 10f));
            Assert.IsFalse(UnderwaterSense.GatesBySurface("", 10f), "dry");
        }

        [Test]
        public void AboveTheSurfaceGetsNoLookWhenHeld()
        {
            const float surface = 121.3f;
            Assert.AreEqual(0f, UnderwaterParams.Wet(true, surface, eyeY: 260f, pointY: 197f), 1e-6f, "the dry platform");
            Assert.AreEqual(1f, UnderwaterParams.Wet(true, surface, eyeY: 260f, pointY: 60f), 1e-6f, "the pool's floor");
            Assert.AreEqual(0.5f, UnderwaterParams.Wet(true, surface, eyeY: 260f, pointY: surface), 1e-6f, "on the surface");
            Assert.AreEqual(1f, UnderwaterParams.Wet(true, surface, eyeY: 100f, pointY: 197f), 1e-6f, "the eye under water sees all through it");
            Assert.AreEqual(1f, UnderwaterParams.Wet(false, surface, eyeY: 260f, pointY: 197f), 1e-6f, "not held: the whole view");
            float a = UnderwaterParams.Wet(true, surface, 260f, surface + UnderwaterParams.GateSoft * .5f);
            float b = UnderwaterParams.Wet(true, surface, 260f, surface - UnderwaterParams.GateSoft * .5f);
            Assert.That(a, Is.GreaterThan(0f).And.LessThan(0.5f), "eased above");
            Assert.That(b, Is.GreaterThan(0.5f).And.LessThan(1f), "eased below");
        }

        // lane B381, the steady rule (bjyt08: "some of the effects over the screen here flash a bit"): no pixel's share of
        // the look may jump from one frame to the next while the camera moves smoothly, here the eye crossing a held
        // room's surface (a camera that bobs at the water line would flash the whole look on and off)
        [Test]
        public void TheLookNeverJumpsAsTheEyeCrossesTheSurface()
        {
            const float surface = 121.3f;
            foreach (float pointY in new[] { 60f, surface - 1f, surface, surface + 1f, 197f })
            {
                float last = UnderwaterParams.Wet(true, surface, surface + 8f, pointY);
                for (float eye = surface + 8f; eye >= surface - 8f; eye -= 0.05f)
                {
                    float w = UnderwaterParams.Wet(true, surface, eye, pointY);
                    Assert.That(Mathf.Abs(w - last), Is.LessThanOrEqualTo(0.02f),
                        $"point {pointY}: the look jumps {last:F3} -> {w:F3} with the eye at {eye:F2}");
                    last = w;
                }
            }
            Assert.AreEqual(1f, UnderwaterParams.Wet(true, surface, surface - 8f, 197f), 1e-6f, "well under: the whole view");
            Assert.AreEqual(0f, UnderwaterParams.Wet(true, surface, surface + 8f, 197f), 1e-6f, "well above: the platform dry");
        }

        [Test]
        public void TheGateReachesTheShaderOnlyForAnOverlayRoom()
        {
            var sense = new UnderwaterSense();
            sense.TickAt("/map/bjyt/bjyt02/", false, 0, listedOverlay: true, flatRoom: false, grid: false, swimGrid: false, now: 10);
            sense.SurfaceForTest = 121.3f;
            Assert.AreEqual("overlay", sense.Why);
            var g = UnderwaterParams.GateOf(sense);
            Assert.AreEqual(1f, g.x, "held");
            Assert.AreEqual(UnderwaterParams.GateSoft, g.y);
            var wet = new UnderwaterSense();
            wet.TickAt("/map/bjyt/bjyt08/", false, BattleView.WaterField, listedOverlay: false, flatRoom: false, grid: true, swimGrid: true, now: 10);
            wet.SurfaceForTest = -4f;
            Assert.AreEqual("field", wet.Why);
            Assert.AreEqual(0f, UnderwaterParams.GateOf(wet).x, "bjyt08 keeps today's look");
        }

        // B381 review: OpenGL Core (!UNITY_REVERSED_Z) stores raw depth in [0, 1] while clip-space Z is [-1, 1],
        // so WorldAt must remap raw via UNITY_NEAR_CLIP_VALUE; sky depth must not be a no-op lerp; and screen-space
        // derivatives (ddx/ddy, implicit LOD sampling) and wobble sines must not sit on the wrong side of wet <= 0.
        [Test]
        public void UnderwaterShaderHandlesOpenGlDepthAndKeepsDerivativesBeforeEarlyOut()
        {
            var shader = Resources.Load<Shader>("UnderwaterLook");
            Assert.IsNotNull(shader, "UnderwaterLook shader is in Resources");
            Assert.IsTrue(shader.isSupported, "UnderwaterLook shader compiles and is supported");

            string path = System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Look/Underwater/Resources/UnderwaterLook.shader");
            string src = System.IO.File.ReadAllText(path);

            int worldAt = src.IndexOf("float3 WorldAt(", System.StringComparison.Ordinal);
            int isSky = src.IndexOf("bool IsSky(", System.StringComparison.Ordinal);
            Assert.That(worldAt, Is.GreaterThan(0));
            Assert.That(isSky, Is.GreaterThan(worldAt));
            string worldAtBody = src.Substring(worldAt, isSky - worldAt);
            Assert.That(worldAtBody, Does.Contain("!UNITY_REVERSED_Z"), "WorldAt must handle OpenGL non-reversed Z");
            Assert.That(worldAtBody, Does.Contain("UNITY_NEAR_CLIP_VALUE"), "WorldAt must remap [0, 1] raw depth to OpenGL clip Z");

            Assert.That(src, Does.Not.Contain("lerp(raw, UNITY_RAW_FAR_CLIP_VALUE"), "sky fallback must not be a no-op lerp against raw");

            int frag = src.IndexOf("float4 Frag(", System.StringComparison.Ordinal);
            int motes = src.IndexOf("// ---- motes ----", System.StringComparison.Ordinal);
            Assert.That(frag, Is.GreaterThan(0));
            Assert.That(motes, Is.GreaterThan(frag));
            string fragBody = src.Substring(frag, motes - frag);

            int earlyOut = fragBody.IndexOf("if (wet <= 0)", System.StringComparison.Ordinal);
            Assert.That(earlyOut, Is.GreaterThan(0), "Frag keeps the wet <= 0 early-out");
            string beforeEarlyOut = fragBody.Substring(0, earlyOut);
            string afterEarlyOut = fragBody.Substring(earlyOut);

            Assert.That(beforeEarlyOut, Does.Not.Contain("sin("), "wobble sines must not run before the wet <= 0 early-out");
            Assert.That(beforeEarlyOut, Does.Contain("ddx("), "ddx must run before non-uniform early return");
            Assert.That(beforeEarlyOut, Does.Contain("ddy("), "ddy must run before non-uniform early return");
            Assert.That(afterEarlyOut, Does.Not.Contain("ddx("), "no ddx after non-uniform early return");
            Assert.That(afterEarlyOut, Does.Not.Contain("ddy("), "no ddy after non-uniform early return");
            Assert.That(afterEarlyOut, Does.Not.Contain("SAMPLE_TEXTURE2D_X("), "no implicit-LOD texture sample after non-uniform early return");

            string moteBody = src.Substring(motes);
            int vertMote = moteBody.IndexOf("VertMote(", System.StringComparison.Ordinal);
            int fragMote = moteBody.IndexOf("FragMote(", System.StringComparison.Ordinal);
            string vertMoteBody = moteBody.Substring(vertMote, fragMote - vertMote);
            Assert.That(vertMoteBody, Does.Contain("if (wet <= 0)"), "VertMote culls dry motes before rasterization");
        }

        // B381 review: UnderwaterRuntime must run after FoliageRuntime (160) so FoliageRuntime.WaterLevel is already
        // updated for the current room on frame 0, and UnderwaterSense must clear Surface on room/battle transitions.
        [Test]
        public void UnderwaterRuntimeExecutesAfterFoliageRuntime()
        {
            var uwOrder = (DefaultExecutionOrder)System.Attribute.GetCustomAttribute(
                typeof(UnderwaterRuntime), typeof(DefaultExecutionOrder));
            var folOrder = (DefaultExecutionOrder)System.Attribute.GetCustomAttribute(
                typeof(FFXU.Runtime.Looks.Foliage.FoliageRuntime), typeof(DefaultExecutionOrder));
            Assert.IsNotNull(uwOrder);
            Assert.IsNotNull(folOrder);
            Assert.That(uwOrder.order, Is.GreaterThan(folOrder.order),
                "UnderwaterRuntime must run after FoliageRuntime so WaterLevel is never stale on frame 0");
        }

        [Test]
        public void SurfaceAndGateClearOnRoomAndBattleTransitions()
        {
            var sense = new UnderwaterSense();
            sense.TickAt("/map/bjyt/bjyt02/", battle: false, water: 0, listedOverlay: true, flatRoom: false, grid: false, swimGrid: false, now: 10);
            sense.SurfaceForTest = 121.3f;
            Assert.AreEqual(1f, UnderwaterParams.GateOf(sense).x, "bjyt02 is gated");

            // Room change into a fully underwater room must clear Surface and Gate immediately
            sense.TickAt("/map/stbv/stbv00/", battle: false, water: BattleView.WaterField, listedOverlay: false, flatRoom: false, grid: true, swimGrid: false, now: 10.05);
            Assert.IsNull(sense.Surface, "old room's Surface must not survive a room transition");
            Assert.AreEqual(Vector4.zero, UnderwaterParams.GateOf(sense), "gate must clear in a fully underwater room");

            // Re-enter bjyt02 then enter a battle: Surface and Gate must clear
            sense.TickAt("/map/bjyt/bjyt02/", battle: false, water: 0, listedOverlay: true, flatRoom: false, grid: false, swimGrid: false, now: 20);
            sense.SurfaceForTest = 121.3f;
            sense.TickAt("/map/bjyt/bjyt02/", battle: true, water: BattleView.WaterBattle, listedOverlay: false, flatRoom: false, grid: false, swimGrid: false, now: 20.05);
            Assert.IsNull(sense.Surface, "field room's Surface must clear on entering a battle");
            Assert.AreEqual(Vector4.zero, UnderwaterParams.GateOf(sense), "battle must not keep the field gate");

            Assert.AreEqual(121.3f, UnderwaterSense.ResolveSurface(121.3f, 99f));
            Assert.AreEqual(121.3f, UnderwaterSense.ResolveSurface(null, 121.3f), "fallback surface when foliage is off");
            Assert.IsNull(UnderwaterSense.ResolveSurface(null, null));
        }

        // B381 review: dev-only census must never activate in release builds, must confine output and shot paths inside
        // Paths.Data, and must sanitize tags so no look/level argument can traverse outside its folder.
        [Test]
        public void CensusNeverRunsInReleaseAndNeverWritesOutsideItsFolder()
        {
            Assert.IsFalse(UnderwaterCensus.Allowed(isDev: false, "census"), "release builds never run census");
            Assert.IsFalse(UnderwaterCensus.Allowed(isDev: true, null));
            Assert.IsFalse(UnderwaterCensus.Allowed(isDev: true, ""));
            Assert.IsTrue(UnderwaterCensus.Allowed(isDev: true, "census"));

            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ffxu-census-root");
            Assert.IsNotNull(UnderwaterCensus.ResolveDirInRoot(root, "census"));
            Assert.IsNotNull(UnderwaterCensus.ResolveDirInRoot(root, System.IO.Path.Combine(root, "sub")));
            Assert.IsNull(UnderwaterCensus.ResolveDirInRoot(root, "../escape"), "relative traversal rejected");
            Assert.IsNull(UnderwaterCensus.ResolveDirInRoot(root, "../../etc"), "parent traversal rejected");
            Assert.IsNull(UnderwaterCensus.ResolveDirInRoot(root, root + "-sibling"), "sibling prefix rejected");
            Assert.IsNull(UnderwaterCensus.ResolveDirInRoot(root, System.IO.Path.GetTempPath()), "outside root rejected");

            string safe = UnderwaterCensus.SafeSegment("../../evil/look");
            Assert.That(safe, Does.Not.Contain(".."));
            Assert.That(safe, Does.Not.Contain("/"));
            Assert.That(safe, Does.Not.Contain("\\"));

            Assert.IsNotNull(UnderwaterCensus.ResolveChildPath(root, "frames-bjyt02-0-rem.tsv"));
            Assert.IsNull(UnderwaterCensus.ResolveChildPath(root, "../outside.tsv"), "child path traversal rejected");
        }

        // B381 review: at 120 fps / x2, a single 60 Hz game-update drop spans 2 rendered frames ([50, 60, 60, 50]);
        // a 1-frame-only reversal check misses it.
        [Test]
        public void CensusDetectsTwoFrameSingleUpdateOverlayDrops()
        {
            float[] Frame(float luma)
            {
                var row = new float[16 * 9 + 1];
                for (int i = 0; i < row.Length; i++) row[i] = luma;
                return row;
            }
            var frames = new System.Collections.Generic.List<float[]>
            {
                Frame(50f), Frame(60f), Frame(60f), Frame(50f), Frame(50f)
            };
            var res = UnderwaterCensus.ComputeFlicker(frames);
            Assert.GreaterOrEqual(res.CellFlash, 16 * 9, "2-frame single-update drop must register as cell flashes");
        }

        [Test]
        public void TargetOutlineShaderProvidesGridWarpPassesForUnderwaterDistortion()
        {
            var shader = Resources.Load<Shader>("TargetOutline");
            Assert.IsNotNull(shader, "TargetOutline shader is in Resources");
            Assert.IsTrue(shader.isSupported, "TargetOutline shader compiles and is supported");
            var mat = new Material(shader);
            try
            {
                Assert.That(mat.passCount, Is.GreaterThanOrEqualTo(7), "passes 0..6 including GridWarp and GridWarpPoint");
                Assert.That(mat.GetPassName(5), Is.EqualTo("GridWarp"));
                Assert.That(mat.GetPassName(6), Is.EqualTo("GridWarpPoint"));
            }
            finally { Object.DestroyImmediate(mat); }
        }
    }
}
