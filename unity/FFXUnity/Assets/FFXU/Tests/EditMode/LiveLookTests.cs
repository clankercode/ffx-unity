// FFXU (lane B67, live-look): the one Classic / Remastered state and each feature's switch, without a game or a GPU.
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.AntiAliasing;
using FFXU.Runtime.Looks.Fire;
using FFXU.Runtime.Looks.Foliage;
using FFXU.Runtime.Looks.Underwater;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Battle.Overdrive;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class LiveLookTests
    {
        [TearDown] public void TearDown() => LiveLook.ForgetForTest();

        // ---- the state ---------------------------------------------------------------------------------------------

        [Test]
        public void TheCommandLineValueIsParsed()
        {
            Assert.That(LiveLook.Parse("classic"), Is.True);
            Assert.That(LiveLook.Parse("Classic"), Is.True);
            Assert.That(LiveLook.Parse("original"), Is.True);
            Assert.That(LiveLook.Parse("remastered"), Is.False);
            Assert.That(LiveLook.Parse("new"), Is.False);
            Assert.That(LiveLook.Parse(null), Is.Null);
            Assert.That(LiveLook.Parse("sepia"), Is.Null);
        }

        [Test]
        public void ASwitchRaisesTheEventOnceAndCountsIt()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            var seen = new List<bool>();
            LiveLook.Changed += seen.Add;
            Assert.That(LiveLook.Toggle("test"), Is.True);
            Assert.That(LiveLook.Classic, Is.True);
            Assert.That(LiveLook.Revision, Is.EqualTo(1));
            Assert.That(LiveLook.Set(true, "test"), Is.True, "already Classic: no change, but not refused");
            Assert.That(LiveLook.Revision, Is.EqualTo(1));
            Assert.That(LiveLook.Toggle("test"), Is.True);
            Assert.That(LiveLook.Classic, Is.False);
            Assert.That(seen, Is.EqualTo(new[] { true, false }));
            Assert.That(LiveLook.Switchable, Is.True);
            Assert.That(LiveLook.ClassicOnly, Is.False);
        }

        [Test]
        public void TheCommandLinePinsTheLook()
        {
            LiveLook.ResetForTest(classic: true, pinned: true);
            int raised = 0;
            LiveLook.Changed += _ => raised++;
            Assert.That(LiveLook.Toggle("F7"), Is.False, "F7 refused");
            Assert.That(LiveLook.Set(false, "Settings"), Is.False, "the row refused");
            Assert.That(LiveLook.Classic, Is.True);
            Assert.That(LiveLook.Revision, Is.Zero);
            Assert.That(raised, Is.Zero);
            Assert.That(LiveLook.ClassicOnly, Is.True, "--look=classic builds nothing Remastered");
#pragma warning disable CS0618 // the old name, kept for lanes in flight
            Assert.That(GameSettings.ForceClassic, Is.True, "the old name forwards to the live state");
#pragma warning restore CS0618

            LiveLook.ResetForTest(classic: false, pinned: true);
            Assert.That(LiveLook.Toggle("F7"), Is.False);
            Assert.That(LiveLook.ClassicOnly, Is.False, "--look=remastered: pinned, not Classic");
        }

        [Test]
        public void TheSavedSettingRoundTripsAndDefaultsToRemastered()
        {
            Assert.That(new UserSettings().ClassicLook, Is.False);
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ffxu-live-look-" + Guid.NewGuid().ToString("N"));
            try
            {
                var s = new UserSettings { ClassicLook = true };
                s.Save(dir);
                Assert.That(UserSettings.Load(dir).ClassicLook, Is.True);
            }
            finally { if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true); }
        }

        [Test]
        public void F7IsAFixedWithheldKey()
        {
            var info = FfxuKeys.Info(FfxuAction.LookToggle);
            Assert.That(info.Default, Is.EqualTo(Key.F7));
            Assert.That(info.Rebindable, Is.False);
            Assert.That(info.Withheld, Is.True, "the game never gets it");
            Assert.That(info.Fixed, Is.EqualTo("F7"));
            Assert.That(FfxuKeys.Withheld(Key.F7), Is.True);
            Assert.That(FfxuKeys.Reserved(Key.F7), Is.True);
        }

        [Test]
        public void TheGraphicsLookRowSwitchesAndSavesTheLook()
        {
            bool savedBefore = UserSettings.Current.ClassicLook;
            GameObject host = null;
            PauseView view = null;
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                host = new GameObject("Live look options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new UnityEngine.UIElements.VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GraphicsPage);
                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Look", out string before), Is.True);
                Assert.That(before, Does.Contain("Remastered"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Look", 1), Is.True);
                Assert.That(LiveLook.Classic, Is.True, "a step switches the look");
                options.LookChanged(true); // the switch's own listener needs Ui.Instance, absent in EditMode
                Assert.That(UserSettings.Current.ClassicLook, Is.True, "and the choice is kept for the next launch");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Look", out string after), Is.True);
                Assert.That(after, Does.Contain("Classic"));
            }
            finally
            {
                UserSettings.Current.ClassicLook = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        // ---- each feature's switch ----------------------------------------------------------------------------------

        [Test]
        public void TheSettingsThatReadTheLookFollowIt()
        {
            var u = new UserSettings { Shadows = 2, Foliage = FoliageQuality.High, Underwater = UnderwaterLook.On };
            LiveLook.ResetForTest(classic: false, pinned: false);
            Assert.That(FoliageRuntime.Effective(u), Is.EqualTo(FoliageQuality.High));
            Assert.That(UnderwaterRuntime.Effective(u), Is.EqualTo(UnderwaterLook.On));
            Assert.That(ShadowSettings.ChangesPipeline(u), Is.True);
            Assert.That(GroundShadowRuleOff(u), Is.False, "Remastered with Shadows on: real shadows, no blobs");

            LiveLook.Toggle("test");
            Assert.That(FoliageRuntime.Effective(u), Is.EqualTo(FoliageQuality.Off));
            Assert.That(FoliageRuntime.Built(u), Is.EqualTo(FoliageQuality.High), "kept built in a switchable run");
            Assert.That(UnderwaterRuntime.Effective(u), Is.EqualTo(UnderwaterLook.Off));
            Assert.That(ShadowSettings.ChangesPipeline(u), Is.False);
            Assert.That(GroundShadowRuleOff(u), Is.True, "Classic draws the ground blobs");
            Assert.That(FoliageRuntime.Label(u), Does.Contain("classic"));

            LiveLook.ResetForTest(classic: true, pinned: true);
            Assert.That(FoliageRuntime.Built(u), Is.EqualTo(FoliageQuality.Off), "--look=classic builds none");
        }

        private static bool GroundShadowRuleOff(UserSettings u) =>
            Runtime.Looks.GroundShadowRule.ShouldDraw((ShadowLevel)u.Shadows, LiveLook.Classic, false);

        [Test]
        public void TheEffectsAndTheFireFollowTheLook()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            var u = UserSettings.Current;
            bool effects = u.RemasteredEffects;
            Assert.That(FireLook.On, Is.EqualTo(effects && (FireLook.Forced ?? true)));
            LiveLook.Toggle("test");
            Assert.That(FireLook.On, Is.False, "Classic hands the fire back");
            Assert.That(RemasterRuntime.Effective(true, LiveLook.Classic), Is.False);
            Assert.That(PyreflyLook.Label(u, null, LiveLook.Classic), Is.EqualTo("Classic (Classic look)"));
        }

        [Test]
        public void ForgettingTakenEventsGivesTheirClassicDrawsBack()
        {
            EffectReplacements.Reset();
            try
            {
                var step = new List<FxEvent>();
                var bytes = new byte[FxEvent.Size];
                Words(1, 67, 0, 1, 1, 0x115d7, 0xfffe0800, 2u | 1u << 8, Bits(-303.5f), Bits(-8.5f), Bits(-461.75f), 44).CopyTo(bytes, 0);
                Assert.That(FxEvent.Decode(bytes, step), Is.True);
                EffectReplacements.Register(EffectReplacements.FootstepKey(FootSurfaces.Sand), new Quiet());
                Assert.That(EffectReplacements.Take(step[0], "/map/bsil/bsil00/"), Is.Not.Null);
                uint word = 3u << 24 | 44u << 8;
                Assert.That(EffectReplacements.Skips(null, word), Is.True, "Remastered: the replacement stands in");
                EffectReplacements.ForgetTaken();
                Assert.That(EffectReplacements.Skips(null, word), Is.False, "Classic: the game's own is drawn again");
            }
            finally { EffectReplacements.Reset(); FootSurfaces.Reset(); }
        }

        private sealed class Quiet : EffectReplacement { }
        private static byte[] Words(params uint[] words)
        {
            var b = new byte[words.Length * 4];
            for (int i = 0; i < words.Length; i++) BitConverter.GetBytes(words[i]).CopyTo(b, i * 4);
            return b;
        }
        private static uint Bits(float f) => (uint)BitConverter.SingleToInt32Bits(f);

        [Test]
        public void AntiAliasingIsOffInClassicAndBackAfter()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            var s = new UserSettings { AntiAliasing = (int)AntiAliasingMode.Smaa };
            try
            {
                AntiAliasingRuntime.Apply(s, null);
                Assert.That(AntiAliasingRuntime.ActiveMode, Is.EqualTo(AntiAliasingMode.Smaa));
                LiveLook.Toggle("test");
                AntiAliasingRuntime.Apply(s, null);
                Assert.That(AntiAliasingRuntime.ActiveMode, Is.EqualTo(AntiAliasingMode.Off));
                Assert.That(AntiAliasingRuntime.ChangesPipeline(s), Is.False);
                LiveLook.Toggle("test");
                AntiAliasingRuntime.Apply(s, null);
                Assert.That(AntiAliasingRuntime.ActiveMode, Is.EqualTo(AntiAliasingMode.Smaa), "the setting was kept");
            }
            finally
            {
                LiveLook.ResetForTest(classic: true, pinned: true);
                AntiAliasingRuntime.Apply(s, null);
            }
        }

        [Test]
        public void ThePipelinesShadowFieldsAreRestoredExactlyInClassic()
        {
            var urp = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
            try
            {
                urp.mainLightShadowmapResolution = 512; urp.shadowCascadeCount = 1; urp.shadowDistance = 77;
                urp.cascade2Split = .3f; urp.cascade4Split = new Vector3(.1f, .3f, .6f); urp.cascadeBorder = .05f;
                urp.shadowDepthBias = .4f; urp.shadowNormalBias = .6f;
                var s = new UserSettings { Shadows = 2 };
                LiveLook.ResetForTest(classic: false, pinned: false);
                ShadowSettings.Apply(s, urp);
                Assert.That(urp.mainLightShadowmapResolution, Is.EqualTo(2048), "Remastered High");
                Assert.That(ShadowSettings.On, Is.True);
                LiveLook.Toggle("test");
                ShadowSettings.Apply(s, urp);
                Assert.That(ShadowSettings.On, Is.False);
                Assert.That(urp.mainLightShadowmapResolution, Is.EqualTo(512));
                Assert.That(urp.shadowCascadeCount, Is.EqualTo(1));
                Assert.That(urp.shadowDistance, Is.EqualTo(77));
                Assert.That(urp.cascade2Split, Is.EqualTo(.3f));
                Assert.That(urp.cascade4Split, Is.EqualTo(new Vector3(.1f, .3f, .6f)));
                Assert.That(urp.cascadeBorder, Is.EqualTo(.05f));
                Assert.That(urp.shadowDepthBias, Is.EqualTo(.4f));
                Assert.That(urp.shadowNormalBias, Is.EqualTo(.6f));
                LiveLook.Toggle("test");
                ShadowSettings.Apply(s, urp);
                Assert.That(urp.mainLightShadowmapResolution, Is.EqualTo(2048), "and Remastered again");
            }
            finally
            {
                LiveLook.ResetForTest(classic: true, pinned: true);
                ShadowSettings.Apply(new UserSettings(), null);
                UnityEngine.Object.DestroyImmediate(urp);
            }
        }

        [Test]
        public void ShadowCastersAndReceiversStayReadyInASwitchableRun()
        {
            var shader = Shader.Find("FFXU/Classic/Map");
            Assume.That(shader, Is.Not.Null, "the classic map shader is in the project");
            var m = new Material(shader);
            var go = new GameObject("caster");
            try
            {
                m.SetFloat("_SrcBlend", (float)BlendMode.One); m.SetFloat("_DstBlend", (float)BlendMode.Zero);
                var r = go.AddComponent<MeshRenderer>();
                LiveLook.ResetForTest(classic: true, pinned: false);
                ShadowSettings.Material(m, "map");
                ShadowSettings.Renderer(r, "chr", null);
                Assert.That(m.GetFloat("_ShadowReceive"), Is.EqualTo(1), "a live Classic keeps the receive flag (the keyword is off)");
                Assert.That(r.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
                LiveLook.ResetForTest(classic: true, pinned: true);
                ShadowSettings.Material(m, "map");
                ShadowSettings.Renderer(r, "chr", null);
                Assert.That(m.GetFloat("_ShadowReceive"), Is.EqualTo(0), "--look=classic: as before this lane");
                Assert.That(r.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(m); }
        }

        [Test]
        public void PickupToastsGiveWayInClassic()
        {
            Assume.That(PickupToasts.Forced, Is.Null, "no --pickups= in the test run");
            LiveLook.ResetForTest(classic: false, pinned: false);
            bool remastered = PickupToasts.Active;
            Assert.That(remastered, Is.EqualTo(!UserSettings.Current.ClassicPickups));
            LiveLook.Toggle("test");
            Assert.That(PickupToasts.Active, Is.False, "Classic: the game's own window");
        }

        [Test]
        public void TheScreenPassesFollowTheLook()
        {
            Assert.That(Runtime.Looks.ScreenPasses.ScreenPassesRuntime.ClassicLook(null, true), Is.True);
            Assert.That(Runtime.Looks.ScreenPasses.ScreenPassesRuntime.ClassicLook(null, false), Is.False);
            Assert.That(Runtime.Looks.ScreenPasses.ScreenPassesRuntime.ClassicLook("remastered", true), Is.False, "--screen-look wins");
        }

        [Test]
        public void SavedClassicLookAppliesOnStartupUnlessPinned()
        {
            Assume.That(LiveLook.Parse(GameSettings.Arg("look")), Is.Null, "no --look= in the EditMode runner");
            bool savedBefore = UserSettings.Current.ClassicLook;
            try
            {
                UserSettings.Current.ClassicLook = true;
                LiveLook.ForgetForTest();
                Assert.That(LiveLook.Classic, Is.True);
                Assert.That(LiveLook.Pinned, Is.False);
                Assert.That(LiveLook.ClassicOnly, Is.False);
                UserSettings.Current.ClassicLook = false;
                LiveLook.ForgetForTest();
                Assert.That(LiveLook.Classic, Is.False);
            }
            finally
            {
                UserSettings.Current.ClassicLook = savedBefore;
            }
        }

        [Test]
        public void ThePinnedLookRowShowsCommandLineAndClassicBlocksRemasterRows()
        {
            var prefs = UserSettings.Current;
            bool savedLook = prefs.ClassicLook, savedPyre = prefs.ClassicPyreflies;
            var savedFoliage = prefs.Foliage;
            GameObject host = null;
            PauseView view = null;
            try
            {
                LiveLook.ResetForTest(classic: true, pinned: true);
                prefs.ClassicLook = false;
                prefs.ClassicPyreflies = false;
                prefs.Foliage = FoliageQuality.High;
                host = new GameObject("Live look pinned options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GraphicsPage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Look", out string lookText), Is.True);
                Assert.That(lookText, Does.Contain("(command line)"));
                Assert.That(lookText, Does.Contain("Classic"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Look", 1), Is.True);
                Assert.That(LiveLook.Classic, Is.True, "pinned row cannot switch");
                Assert.That(prefs.ClassicLook, Is.False, "pinned row does not overwrite saved setting");

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Pyreflies", 1), Is.True);
                Assert.That(prefs.ClassicPyreflies, Is.False, "Classic blocks Pyreflies mutation");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Foliage", 1), Is.True);
                Assert.That(prefs.Foliage, Is.EqualTo(FoliageQuality.High), "Classic blocks Foliage mutation");
            }
            finally
            {
                prefs.ClassicLook = savedLook;
                prefs.ClassicPyreflies = savedPyre;
                prefs.Foliage = savedFoliage;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void RepeatedTogglesDoNotLeakPassesOrDriftShadowFields()
        {
            var urp = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
            int passesBefore = LookPasses.Count;
            try
            {
                urp.mainLightShadowmapResolution = 512; urp.shadowCascadeCount = 1; urp.shadowDistance = 77;
                urp.cascade2Split = .3f; urp.cascade4Split = new Vector3(.1f, .3f, .6f); urp.cascadeBorder = .05f;
                urp.shadowDepthBias = .4f; urp.shadowNormalBias = .6f;
                var s = new UserSettings { Shadows = 2, AntiAliasing = (int)AntiAliasingMode.Smaa };
                LiveLook.ResetForTest(classic: true, pinned: false);
                ShadowSettings.Apply(s, urp);
                AntiAliasingRuntime.Apply(s, urp);
                int classicPasses = LookPasses.Count;

                for (int i = 0; i < 10; i++)
                {
                    LiveLook.Toggle("test"); // -> Remastered
                    ShadowSettings.Apply(s, urp);
                    AntiAliasingRuntime.Apply(s, urp);
                    Assert.That(LookPasses.Count, Is.EqualTo(classicPasses + 1), $"iter {i}: exactly one AA pass added");
                    Assert.That(urp.mainLightShadowmapResolution, Is.EqualTo(2048));

                    LiveLook.Toggle("test"); // -> Classic
                    ShadowSettings.Apply(s, urp);
                    AntiAliasingRuntime.Apply(s, urp);
                    Assert.That(LookPasses.Count, Is.EqualTo(classicPasses), $"iter {i}: AA pass removed cleanly");
                    Assert.That(urp.mainLightShadowmapResolution, Is.EqualTo(512));
                    Assert.That(urp.shadowDistance, Is.EqualTo(77));
                }
            }
            finally
            {
                LiveLook.ResetForTest(classic: true, pinned: true);
                ShadowSettings.Apply(new UserSettings(), null);
                AntiAliasingRuntime.Apply(new UserSettings(), null);
                Assert.That(LookPasses.Count, Is.EqualTo(passesBefore));
                UnityEngine.Object.DestroyImmediate(urp);
            }
        }

        [Test]
        public void BattleUiLookClassesFollowRepeatedSwitches()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            var safe = new VisualElement();
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            safe.Add(helpBox);
            helpBox.Add(helpLabel);
            var sensor = new SensorView(safe, helpBox, helpLabel, false);
            var overdrive = new OverdriveScreens(safe);
            var camBar = new BattleCameraBar(safe, new BattleCameras());

            var battleSnap = new Api.Snapshot();
            battleSnap.World.Battle = true;
            for (int i = 0; i < 5; i++)
            {
                LiveLook.Toggle("test"); // -> Classic
                sensor.SetClassic(true);
                overdrive.Render(null, battleSnap);
                camBar.Render(battleSnap, null, false);
                Assert.That(helpBox.ClassListContains("sensor-classic"), Is.True);
                Assert.That(sensor.ScanPanel.ClassListContains("scan-classic"), Is.True);
                Assert.That(overdrive.Swordplay.Root.ClassListContains("od-classic"), Is.True);
                Assert.That(overdrive.Bushido.Root.ClassListContains("od-classic"), Is.True);
                Assert.That(overdrive.Fury.Root.ClassListContains("od-classic"), Is.True);
                Assert.That(overdrive.Slots.Root.ClassListContains("od-classic"), Is.True);
                Assert.That(camBar.Tool.ClassListContains("cam-classic"), Is.True);

                LiveLook.Toggle("test"); // -> Remastered
                sensor.SetClassic(false);
                overdrive.Render(null, battleSnap);
                camBar.Render(battleSnap, null, false);
                Assert.That(helpBox.ClassListContains("sensor-classic"), Is.False);
                Assert.That(sensor.ScanPanel.ClassListContains("scan-classic"), Is.False);
                Assert.That(overdrive.Swordplay.Root.ClassListContains("od-classic"), Is.False);
                Assert.That(overdrive.Bushido.Root.ClassListContains("od-classic"), Is.False);
                Assert.That(overdrive.Fury.Root.ClassListContains("od-classic"), Is.False);
                Assert.That(overdrive.Slots.Root.ClassListContains("od-classic"), Is.False);
                Assert.That(camBar.Tool.ClassListContains("cam-classic"), Is.False);
            }
        }

        [Test]
        public void GameRowLabelHelpersFollowClassicAndOverrides()
        {
            var ragOn = new UserSettings { Ragdolls = true, ClassicPickups = false };
            var ragOff = new UserSettings { Ragdolls = false, ClassicPickups = true };

            // KO'd fighters
            Assert.That(OptionsPanel.RagdollLabel(ragOn, classic: false), Is.EqualTo("Ragdoll"));
            Assert.That(OptionsPanel.RagdollLabel(ragOff, classic: false), Is.EqualTo("Classic"));
            Assert.That(OptionsPanel.RagdollLabel(ragOn, classic: true), Is.EqualTo("Classic (Classic look)"));
            Assert.That(OptionsPanel.RagdollLabel(ragOff, classic: true), Is.EqualTo("Classic (Classic look)"));
            Assert.That(OptionsPanel.RagdollLabel(ragOn, classic: true, forced: true), Is.EqualTo("Classic (Classic look)"));
            Assert.That(OptionsPanel.RagdollLabel(ragOn, classic: false, forced: false), Is.EqualTo("Classic (this run)"));

            // Item pickups
            Assert.That(OptionsPanel.PickupsLabel(ragOn, classic: false), Is.EqualTo("Toast"));
            Assert.That(OptionsPanel.PickupsLabel(ragOff, classic: false), Is.EqualTo("Classic message"));
            Assert.That(OptionsPanel.PickupsLabel(ragOn, classic: true), Is.EqualTo("Classic message (Classic look)"));
            Assert.That(OptionsPanel.PickupsLabel(ragOff, classic: true), Is.EqualTo("Classic message (Classic look)"));
            Assert.That(OptionsPanel.PickupsLabel(ragOn, classic: true, forced: false), Is.EqualTo("Classic message (Classic look)"));
            Assert.That(OptionsPanel.PickupsLabel(ragOn, classic: true, forced: true), Is.EqualTo("Toast (this run)"));
            Assert.That(OptionsPanel.PickupsLabel(ragOn, classic: false, forced: false), Is.EqualTo("Classic message (this run)"));
        }

        [Test]
        public void GameAndGraphicsRemasterRowsShowClassicLookGreyedAndUnchangeableInClassic()
        {
            Assume.That(PickupToasts.Forced, Is.Null, "no --pickups= in the EditMode runner");
            Assume.That(OptionsPanel.ParseRagdollArg(GameSettings.Arg("ragdolls")), Is.Null, "no --ragdolls= in the EditMode runner");
            var prefs = UserSettings.Current;
            bool savedLook = prefs.ClassicLook, savedRag = prefs.Ragdolls, savedPickups = prefs.ClassicPickups;
            GameObject host = null;
            PauseView view = null;
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                prefs.ClassicLook = false;
                prefs.Ragdolls = true;
                prefs.ClassicPickups = false;

                host = new GameObject("Live look game rows test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                // Remastered: saved choices shown, enabled, not greyed.
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "KO'd fighters", out string ragRem), Is.True);
                Assert.That(ragRem, Does.Contain("Ragdoll").And.Contain("‹"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "KO'd fighters", out bool ragEn, out bool ragGrey), Is.True);
                Assert.That(ragEn, Is.True);
                Assert.That(ragGrey, Is.False);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Item pickups", out string pickRem), Is.True);
                Assert.That(pickRem, Does.Contain("Toast").And.Contain("‹"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "Item pickups", out bool pickEn, out bool pickGrey), Is.True);
                Assert.That(pickEn, Is.True);
                Assert.That(pickGrey, Is.False);

                // Switch live to Classic: Game and Graphics remaster rows show "(Classic look)", greyed and unchangeable.
                LiveLook.Toggle("test");
                options.LookChanged(true);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "KO'd fighters", out string ragCla), Is.True);
                Assert.That(ragCla, Does.Contain("Classic (Classic look)").And.Not.Contain("‹"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "KO'd fighters", out ragEn, out ragGrey), Is.True);
                Assert.That(ragEn, Is.False);
                Assert.That(ragGrey, Is.True);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Item pickups", out string pickCla), Is.True);
                Assert.That(pickCla, Does.Contain("Classic message (Classic look)").And.Not.Contain("‹"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "Item pickups", out pickEn, out pickGrey), Is.True);
                Assert.That(pickEn, Is.False);
                Assert.That(pickGrey, Is.True);

                foreach (var gfxRow in new[] { "Pyreflies", "Foliage", "Vines", "Path detail", "Shadows", "Underwater", "Anti-aliasing" })
                {
                    Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, gfxRow, out bool gEn, out bool gGrey), Is.True, gfxRow);
                    Assert.That(gEn, Is.False, $"{gfxRow} disabled in Classic");
                    Assert.That(gGrey, Is.True, $"{gfxRow} greyed in Classic");
                }

                // Stepping in Classic must not mutate saved preferences.
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "KO'd fighters", 1), Is.True);
                Assert.That(prefs.Ragdolls, Is.True, "Classic blocks KO'd fighters mutation");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Item pickups", 1), Is.True);
                Assert.That(prefs.ClassicPickups, Is.False, "Classic blocks Item pickups mutation");

                // Switch live back to Remastered: saved choices return, enabled and un-greyed.
                LiveLook.Toggle("test");
                options.LookChanged(false);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "KO'd fighters", out string ragBack), Is.True);
                Assert.That(ragBack, Does.Contain("Ragdoll").And.Contain("‹"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "KO'd fighters", out ragEn, out ragGrey), Is.True);
                Assert.That(ragEn, Is.True);
                Assert.That(ragGrey, Is.False);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Item pickups", out string pickBack), Is.True);
                Assert.That(pickBack, Does.Contain("Toast").And.Contain("‹"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "Item pickups", out pickEn, out pickGrey), Is.True);
                Assert.That(pickEn, Is.True);
                Assert.That(pickGrey, Is.False);

                // Stepping works again in Remastered.
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "KO'd fighters", 1), Is.True);
                Assert.That(prefs.Ragdolls, Is.False);
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Item pickups", 1), Is.True);
                Assert.That(prefs.ClassicPickups, Is.True);
            }
            finally
            {
                prefs.ClassicLook = savedLook;
                prefs.Ragdolls = savedRag;
                prefs.ClassicPickups = savedPickups;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        // ---- lane B86: F7 status toast ------------------------------------------------------------------------------

        [Test]
        public void LookToastFormatsClassicRemasteredAndPinnedMessages()
        {
            Assert.That(LookToast.Message(classic: false, pinned: false), Is.EqualTo("Look: Remastered"));
            Assert.That(LookToast.Message(classic: true, pinned: false), Is.EqualTo("Look: Classic"));
            Assert.That(LookToast.Message(classic: true, pinned: true), Is.EqualTo("Look: Classic (set by the command line)"));
            Assert.That(LookToast.Message(classic: false, pinned: true), Is.EqualTo("Look: Remastered (set by the command line)"));
            Assert.That(LookToast.KeyHint, Is.EqualTo("F7"));
        }

        [Test]
        public void LookToastReplacesOnSecondPressAndHidesAfterDuration()
        {
            var parent = new VisualElement();
            var toast = new LookToast(parent);
            Assert.That(toast.Shown, Is.False);
            Assert.That(toast.Text, Is.Empty);
            Assert.That(toast.Key, Is.EqualTo("F7"));
            Assert.That(toast.Host.childCount, Is.EqualTo(1));

            // First press: Classic
            toast.Show(classic: true, pinned: false, now: 10.0);
            Assert.That(toast.Shown, Is.True);
            Assert.That(toast.Text, Is.EqualTo("Look: Classic"));
            Assert.That(toast.Host.childCount, Is.EqualTo(1), "single toast box, no stack");

            // Still up before expiry
            toast.Tick(11.0);
            Assert.That(toast.Shown, Is.True);

            // Second press while still showing: replaces text in place and extends the timer
            toast.Show(classic: false, pinned: false, now: 11.2);
            Assert.That(toast.Shown, Is.True);
            Assert.That(toast.Text, Is.EqualTo("Look: Remastered"));
            Assert.That(toast.Host.childCount, Is.EqualTo(1), "second press replaces, never stacks");

            // Past the first press's deadline (12.0), still showing because the second press reset the timer to 13.2
            toast.Tick(12.5);
            Assert.That(toast.Shown, Is.True);
            Assert.That(toast.Text, Is.EqualTo("Look: Remastered"));

            // At the second press's deadline (13.2), hides
            toast.Tick(13.2);
            Assert.That(toast.Shown, Is.False);
            Assert.That(toast.Text, Is.Empty);

            // Pinned press: shows command-line status and hides after DurationSeconds
            toast.Show(classic: true, pinned: true, now: 20.0);
            Assert.That(toast.Shown, Is.True);
            Assert.That(toast.Text, Is.EqualTo("Look: Classic (set by the command line)"));
            Assert.That(toast.Host.childCount, Is.EqualTo(1));

            toast.Show(classic: false, pinned: true, now: 20.5);
            Assert.That(toast.Shown, Is.True);
            Assert.That(toast.Text, Is.EqualTo("Look: Remastered (set by the command line)"));
            Assert.That(toast.Host.childCount, Is.EqualTo(1));

            toast.Tick(22.5);
            Assert.That(toast.Shown, Is.False);
        }

        [Test]
        public void LookToastAllocatesNothingWhileShowing()
        {
            var parent = new VisualElement();
            var toast = new LookToast(parent);
            // Warm up all three accent branches and both Show/Tick paths
            toast.Show(classic: true, pinned: false, now: 1.0);
            toast.Show(classic: false, pinned: false, now: 1.1);
            toast.Show(classic: true, pinned: true, now: 1.2);
            toast.Tick(1.5);
            toast.Tick(5.0);

            toast.Show(classic: true, pinned: false, now: 10.0);
            long beforeTick = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++) toast.Tick(10.0 + i * 0.01);
            long tickBytes = GC.GetAllocatedBytesForCurrentThread() - beforeTick;
            Assert.That(tickBytes, Is.Zero, "steady display frames allocate nothing");
        }
    }
}
