using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.SphereGrid;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B30: which game states show the field menu's backdrop, and its fade.</summary>
    public sealed class FieldMenuBackdropTests
    {
        private static Snapshot Field()
        {
            var s = new Snapshot { Save = new Save { Valid = true } };
            s.World.PlayerControl = true;
            return s;
        }

        [TestCase(0x2u, TestName = "the main menu")]
        [TestCase(0x3u, TestName = "the main menu and its window")]
        [TestCase(0x8u, TestName = "Items")]
        [TestCase(0x4u, TestName = "Abilities")]
        [TestCase(0x10u, TestName = "Equipment")]
        [TestCase(0x400u, TestName = "Configuration")]
        [TestCase(0x1000u, TestName = "the weapon shop")]
        [TestCase(0x2000u, TestName = "the item shop")]
        [TestCase(0x200000u, TestName = "Overdrive")]
        public void TheBackdropShowsBehindTheFieldMenu(uint mask)
        {
            var s = Field();
            s.Menus.MainMask = mask;
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: false), Is.True);
        }

        [TestCase(0x4000u, TestName = "name entry")]
        [TestCase(0x20000u, TestName = "the battle results")]
        [TestCase(0x400000u, TestName = "menu mode 0x800000's slot")]
        [TestCase(0x8000u, TestName = "the game's save menu")]
        [TestCase(0x10000u, TestName = "the game's load menu")]
        [TestCase(0x4001u, TestName = "name entry beside the main window's slot")]
        [TestCase(0x8002u, TestName = "the save menu over the main menu")]
        [TestCase(0x84000u, TestName = "name entry beside the sphere grid slot")]
        [TestCase(0u, TestName = "no menu")]
        public void TheBackdropStaysOffOtherScreens(uint mask)
        {
            var s = Field();
            s.Menus.MainMask = mask;
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: false), Is.False);
        }

        [TestCase(0x80000u, false, true, TestName = "sphere grid slot only (transition handoff)")]
        [TestCase(0x80002u, false, true, TestName = "sphere grid slot over the main menu (transition handoff)")]
        [TestCase(0x80000u, true, false, TestName = "sphere grid slot with SphereGrid.Open")]
        [TestCase(0x80002u, true, false, TestName = "sphere grid slot over the main menu with SphereGrid.Open")]
        [TestCase(0x2u, true, false, TestName = "SphereGrid.Open over main menu")]
        [TestCase(0u, true, false, TestName = "SphereGrid.Open with empty MainMask")]
        public void TheSphereGridBackdropFollowsVanillaBackgroundSetting(uint mask, bool gridOpen, bool expectedVanillaShows)
        {
            var s = Field();
            s.Menus.MainMask = mask;
            s.SphereGrid.Open = gridOpen;

            // Default (vanillaSphereGridBg == false): Remastered blurs the world continuously across the Sphere Grid and its transitions.
            Assert.That(UserSettings.Current.VanillaSphereGridBackground, Is.False);
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: false), Is.True,
                "default Remastered keeps field backdrop open on Sphere Grid");
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: false, vanillaSphereGridBg: false), Is.True);

            // Vanilla background ON: transition frames (!SphereGrid.Open) stay covered to prevent overworld flash;
            // once SphereGrid.Open is true, the field backdrop turns off so the vanilla cosmos backdrop takes over.
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: false, vanillaSphereGridBg: true),
                Is.EqualTo(expectedVanillaShows));
            SphereGridBackgroundRules.TestOverride = true;
            try
            {
                Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: false),
                    Is.EqualTo(expectedVanillaShows),
                    "3-arg Shows honours VanillaSphereGridBackground");
            }
            finally
            {
                SphereGridBackgroundRules.ResetForTest();
            }

            // Classic look always keeps the field backdrop off on Sphere Grid regardless of the vanilla bg toggle.
            Assert.That(FieldMenuBackdrop.Shows(s, classic: true, escOpen: false, vanillaSphereGridBg: false), Is.False);
            Assert.That(FieldMenuBackdrop.Shows(s, classic: true, escOpen: false, vanillaSphereGridBg: true), Is.False);
        }

        [Test]
        public void VanillaSphereGridSettingLeavesNonGridFieldMenuBackdropOn()
        {
            var s = Field();
            s.Menus.MainMask = 0x2u;
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: false, vanillaSphereGridBg: true), Is.True,
                "plain Triangle menu still uses the field backdrop when vanilla sphere grid bg is on");
        }

        [Test]
        public void TheClassicLookKeepsThePlainMenu()
        {
            var s = Field();
            s.Menus.MainMask = 0x2;
            Assert.That(FieldMenuBackdrop.Shows(s, classic: true, escOpen: false), Is.False);
        }

        [Test]
        public void TheEscMenuTakesTheBackdropOver()
        {
            var s = Field();
            s.Menus.MainMask = 0x2;
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: true), Is.False, "one backdrop, not two stacked");
        }

        [Test]
        public void NoBackdropWithoutAFieldToBlur()
        {
            var battle = Field();
            battle.Menus.MainMask = 0x2;
            battle.World.Battle = true;
            Assert.That(FieldMenuBackdrop.Shows(battle, false, false), Is.False, "the battle's menus are not the field menu");

            var save = Field();
            save.Menus.MainMask = 0x2;
            save.Menus.SaveState = 1;
            Assert.That(FieldMenuBackdrop.Shows(save, false, false), Is.False, "a save screen");
            save.Menus.SaveState = 0x15;
            Assert.That(FieldMenuBackdrop.Shows(save, false, false), Is.False, "the Al Bhed sphere's save merge");
            save.Menus.SaveState = 0xa;
            Assert.That(FieldMenuBackdrop.Shows(save, false, false), Is.True, "the save machine's idle value after a save");
            save.Menus.SaveState = 0x14;
            Assert.That(FieldMenuBackdrop.Shows(save, false, false), Is.True, "the sphere merge's end state is play");

            var gameMenu = Field();
            gameMenu.Menus.MainMask = 0x2;
            gameMenu.Menus.EscMenu = true;
            Assert.That(FieldMenuBackdrop.Shows(gameMenu, false, false), Is.False, "the game's own Esc menu");

            var noSave = Field();
            noSave.Save.Valid = false;
            noSave.Menus.MainMask = 0x2;
            Assert.That(FieldMenuBackdrop.Shows(noSave, false, false), Is.False, "no field menu without a game in play");
        }

        [Test]
        public void ABackdropThatStartsCutsTheOtherBackdropsGlass()
        {
            // the Esc menu closed back onto the field menu: its glass eases out while the field's starts
            var esc = new PcMenuBackdrop(new UnityEngine.UIElements.VisualElement());
            var field = new PcMenuBackdrop(new UnityEngine.UIElements.VisualElement());
            try
            {
                esc.EaseOutForTest(.8f);
                field.Start();
                Assert.That(esc.GlassFade, Is.EqualTo(0f), "one glass at a time, not two stacked for the fade");
                Assert.That(esc.GlassTarget, Is.EqualTo(0f));
                field.Stop();
                // and the other way: the Esc menu opened just after the field menu closed
                field.EaseOutForTest(.5f);
                esc.Start();
                Assert.That(field.GlassFade, Is.EqualTo(0f));
                esc.Stop();
                // a menu reopened while its own glass eases out keeps it (its open starts again from the still)
                esc.EaseOutForTest(.5f);
                esc.Start();
                Assert.That(esc.GlassFade, Is.EqualTo(.5f));
                esc.Stop();
            }
            finally { esc.Dispose(); field.Dispose(); }
        }

        [Test]
        public void TheFieldBackdropFadesLikeTheEscMenus()
        {
            Assert.That(PcMenuBackdrop.FadeSeconds, Is.EqualTo(.2f));
            foreach (float rate in new[] { 30f, 60f, 144f })
            {
                float open = 0f;
                int frames = 0;
                while (open < 1f && frames < 1000)
                {
                    open = PcMenuBackdrop.Step(open, PcMenuBackdrop.FadeTarget(MenuBackground.Glass, started: true, live: false), 1f / rate);
                    frames++;
                }
                Assert.That(frames / rate, Is.EqualTo(.2f).Within(1.01f / rate), "opening at " + rate + " frames a second");
                float close = open;
                frames = 0;
                while (close > 0f && frames < 1000)
                {
                    close = PcMenuBackdrop.Step(close, PcMenuBackdrop.FadeTarget(MenuBackground.Glass, started: false, live: false), 1f / rate);
                    frames++;
                }
                Assert.That(frames / rate, Is.EqualTo(.2f).Within(1.01f / rate), "and closing");
            }
            Assert.That(PcMenuBackdrop.Ease(0f), Is.EqualTo(0f));
            Assert.That(PcMenuBackdrop.Ease(1f), Is.EqualTo(1f));
            Assert.That(PcMenuBackdrop.Ease(.5f), Is.EqualTo(.5f));
        }

        [Test]
        public void SphereGridBackgroundRulesAndSettingsBehaveCleanly()
        {
            Assert.That(new UserSettings().VanillaSphereGridBackground, Is.False, "OFF by default");
            Assert.That(SphereGridBackgroundRules.Parse("on"), Is.True);
            Assert.That(SphereGridBackgroundRules.Parse("On"), Is.True);
            Assert.That(SphereGridBackgroundRules.Parse("true"), Is.True);
            Assert.That(SphereGridBackgroundRules.Parse("1"), Is.True);
            Assert.That(SphereGridBackgroundRules.Parse("off"), Is.False);
            Assert.That(SphereGridBackgroundRules.Parse("False"), Is.False);
            Assert.That(SphereGridBackgroundRules.Parse("0"), Is.False);
            Assert.That(SphereGridBackgroundRules.Parse(null), Is.Null);
            Assert.That(SphereGridBackgroundRules.Parse(""), Is.Null);
            Assert.That(SphereGridBackgroundRules.Parse("cosmos"), Is.Null);

            Assert.That(SphereGridBackgroundRules.Enabled(false, null), Is.False);
            Assert.That(SphereGridBackgroundRules.Enabled(true, null), Is.True);
            Assert.That(SphereGridBackgroundRules.Enabled(false, true), Is.True);
            Assert.That(SphereGridBackgroundRules.Enabled(true, false), Is.False);

            Assert.That(SphereGridBackgroundRules.Label(false, null), Is.EqualTo("Off"));
            Assert.That(SphereGridBackgroundRules.Label(true, null), Is.EqualTo("On"));
            Assert.That(SphereGridBackgroundRules.Label(false, true), Is.EqualTo("On"));
            Assert.That(SphereGridBackgroundRules.Label(true, false), Is.EqualTo("Off"));

            var basePrefs = new UserSettings();
            var forcedOn = basePrefs.WithOverrides(k => k == "vanilla-sphere-grid-bg" ? "on" : null, _ => false);
            Assert.That(forcedOn.VanillaSphereGridBackground, Is.True);
            basePrefs.VanillaSphereGridBackground = true;
            var forcedOff = basePrefs.WithOverrides(k => k == "vanilla-sphere-grid-bg" ? "off" : null, _ => false);
            Assert.That(forcedOff.VanillaSphereGridBackground, Is.False);

            // Warm CLI cache, then verify 0 B allocation in hot-path helpers.
            var s = Field();
            s.SphereGrid.Open = true;
            s.Menus.MainMask = FieldMenuBackdrop.SphereGridSlot;
            bool shows = FieldMenuBackdrop.Shows(s, classic: false, escOpen: false);
            string label = SphereGridBackgroundRules.Label(false, SphereGridBackgroundRules.CliOverride);
            Assert.That(Allocations.Least(() =>
            {
                shows = FieldMenuBackdrop.Shows(s, classic: false, escOpen: false);
                label = SphereGridBackgroundRules.Label(false, SphereGridBackgroundRules.CliOverride);
            }), Is.EqualTo(0));
            Assert.That(shows, Is.True);
            Assert.That(label, Is.EqualTo("Off"));
        }

        [Test]
        public void OptionsPanelInterfacePageHasVanillaSphereGridBgRowAtEnd()
        {
            var host = new GameObject("Vanilla SG option test");
            PauseView view = null;
            try
            {
                var ui = host.AddComponent<Ui>();
                var root = new VisualElement();
                view = new PauseView(root, ui);
                view.OpenForTest();
                var options = view.Options;
                options.SuppressSaveForTest = true;
                options.Show(null, null);

                // Earlier row index [1] (Auto-hide cursor) remains untouched.
                bool cursorBefore = UserSettings.Current.AutoHideCursor;
                options.ToggleCursorForTest();
                Assert.That(UserSettings.Current.AutoHideCursor, Is.EqualTo(!cursorBefore),
                    "Auto-hide cursor stays at InterfacePage index 1");
                options.ToggleCursorForTest();

                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Vanilla sphere grid bg", out string before), Is.True);
                Assert.That(before, Does.Contain("Off"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Vanilla sphere grid bg", 1), Is.True);
                Assert.That(UserSettings.Current.VanillaSphereGridBackground, Is.True);
                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Vanilla sphere grid bg", out string after), Is.True);
                Assert.That(after, Does.Contain("On"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Vanilla sphere grid bg", 1), Is.True);
                Assert.That(UserSettings.Current.VanillaSphereGridBackground, Is.False);
            }
            finally
            {
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void VanillaBackdropIsLazySafeAndComputesWorldAlignedUvs()
        {
            using var backdrop = new SphereGridVanillaBackdrop();
            Assert.That(backdrop.HasRequested, Is.False, "zero work before EnsureLoaded");
            Assert.That(backdrop.SpaceGridReady, Is.False);
            Assert.That(backdrop.NebulaReady, Is.False);
            Assert.That(backdrop.SigilReady, Is.False);

            // Standard vs Expert VBF texture paths.
            Assert.That(SphereGridVanillaBackdrop.PathFor(0, SphereGridVanillaBackdrop.SlotSpaceGrid),
                Is.EqualTo("ffx_data/gamedata/ps3data/menu/abmap/dat00/tex/d3d11/13568_19.dds.phyre"));
            Assert.That(SphereGridVanillaBackdrop.PathFor(0, SphereGridVanillaBackdrop.SlotNebula),
                Is.EqualTo("ffx_data/gamedata/ps3data/menu/abmap/dat00/tex/d3d11/14336_19.dds.phyre"));
            Assert.That(SphereGridVanillaBackdrop.PathFor(0, SphereGridVanillaBackdrop.SlotSigil),
                Is.EqualTo("ffx_data/gamedata/ps3data/menu/abmap/dat00/tex/d3d11/10000_19.dds.phyre"));
            Assert.That(SphereGridVanillaBackdrop.PathFor(2, SphereGridVanillaBackdrop.SlotSpaceGrid),
                Is.EqualTo("ffx_data/gamedata/ps3data/menu/abmap/dat12/tex/d3d11/13568_19.dds.phyre"));
            // Expert shares dat00/14336_19 (dat12 has no 14336_19 texture in the VBF).
            Assert.That(SphereGridVanillaBackdrop.PathFor(2, SphereGridVanillaBackdrop.SlotNebula),
                Is.EqualTo("ffx_data/gamedata/ps3data/menu/abmap/dat00/tex/d3d11/14336_19.dds.phyre"));
            Assert.That(SphereGridVanillaBackdrop.PathFor(2, SphereGridVanillaBackdrop.SlotSigil),
                Is.EqualTo("ffx_data/gamedata/ps3data/menu/abmap/dat12/tex/d3d11/10000_19.dds.phyre"));

            // Safe no-op in EditMode when StateView3D / ClassicLibrary are not running.
            Assert.DoesNotThrow(() => backdrop.EnsureLoaded(0));
            Assert.DoesNotThrow(() => backdrop.EnsureLoaded(2));
            Assert.That(backdrop.PollReady(), Is.False);
            Assert.That(backdrop.HasRequested, Is.False);

            // Pan & zoom UV continuity for space grid (256-unit tiles).
            var area = new Rect(0f, 0f, 512f, 256f);
            var origin = new Vector2(256f, 128f);
            SphereGridVanillaBackdrop.ComputeSpaceGridUvs(area, Vector2.zero, 1f, origin,
                out float uL1, out float uR1, out float vT1, out float vB1);
            Assert.That(uR1 - uL1, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(vT1 - vB1, Is.EqualTo(1f).Within(1e-4f));

            SphereGridVanillaBackdrop.ComputeSpaceGridUvs(area, Vector2.zero, 0.5f, origin,
                out float uL2, out float uR2, out float vT2, out float vB2);
            Assert.That(uR2 - uL2, Is.EqualTo(4f).Within(1e-4f), "halving zoom scale doubles visible tile span");
            Assert.That(vT2 - vB2, Is.EqualTo(2f).Within(1e-4f));

            SphereGridVanillaBackdrop.ComputeSpaceGridUvs(area, new Vector2(256f, 0f), 1f, origin,
                out float uLPan, out float uRPan, out _, out _);
            Assert.That(uLPan, Is.EqualTo(uL1).Within(1e-4f), "panning exactly 1 tile wraps cleanly");
            Assert.That(uRPan, Is.EqualTo(uR1).Within(1e-4f));

            // Counter-scrolling nebula offsets match AbmapGridMarkUVs cadence.
            SphereGridVanillaBackdrop.ComputeNebulaOffsets(10f, out float uA, out float vA, out float uB, out float vB);
            Assert.That(uA, Is.EqualTo(0.35f).Within(1e-4f));
            Assert.That(vA, Is.EqualTo(0.35f).Within(1e-4f));
            Assert.That(uB, Is.EqualTo(0.65f).Within(1e-4f));
            Assert.That(vB, Is.EqualTo(1.15f).Within(1e-4f));

            // External textures injected for tests are never destroyed by Release().
            var external = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            try
            {
                backdrop.SetTexturesForTest(external, null, null);
                Assert.That(backdrop.SpaceGridReady, Is.True);
                backdrop.Release();
                Assert.That(backdrop.SpaceGridReady, Is.False);
                Assert.That(external != null, Is.True, "caller-owned texture must remain alive after Release()");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(external);
            }
        }
    }
}