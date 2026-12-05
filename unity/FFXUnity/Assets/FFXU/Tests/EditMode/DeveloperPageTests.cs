using System;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>The options' Developer page (its rows and who sees it) and the menu background's settings.</summary>
    public sealed class DeveloperPageTests
    {
        private const string Section = "DeveloperPageTests";

        [TearDown]
        public void RemoveRows()
        {
            DeveloperPage.Remove(Section);
            DeveloperPage.Remove(Section + " 2");
            DeveloperPage.Remove(CausticGlassDeveloperRows.Section);
        }

        [Test]
        public void TheDeveloperPageIsOnlyInDevBuilds()
        {
            string[] pages = { "Display", "Graphics", "Interface" };
            Assert.That(DeveloperPage.Pages(pages, dev: false), Is.SameAs(pages), "a release build's pages are untouched");
            Assert.That(DeveloperPage.Pages(pages, dev: true), Is.EqualTo(new[] { "Display", "Graphics", "Interface", "Developer" }));
            Assert.That(pages.Length, Is.EqualTo(3), "the list given is not changed");
            Assert.That(DeveloperPage.Available, Is.EqualTo(BuildFlavor.IsDev));
            Assert.That(DeveloperPage.Available, Is.EqualTo(!BuildFlavor.IsRelease));
        }

        [Test]
        public void TheOptionsShowTheDeveloperPageOnlyInDevBuilds()
        {
            string[] pages = OptionsPanel.Categories;
            Assert.That(Array.IndexOf(pages, "Interface"), Is.EqualTo(OptionsPanel.InterfacePage));
            if (BuildFlavor.IsDev)
            {
                Assert.That(pages.Length, Is.EqualTo(8)); // lane B62: Mods before Developer
                Assert.That(pages[OptionsPanel.DeveloperPageIndex], Is.EqualTo("Developer"));
                Assert.That(OptionsPanel.DeveloperPageIndex, Is.EqualTo(7), "last, after the player's pages");
            }
            else
            {
                Assert.That(pages.Length, Is.EqualTo(7)); // lane B62: Mods
                Assert.That(OptionsPanel.DeveloperPageIndex, Is.EqualTo(-1));
                Assert.That(pages, Has.No.Member("Developer"));
            }
        }

        [Test]
        public void TheMenuBackgroundIsSavedWithTheUsersSettings()
        {
            string dir = System.IO.Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                Assert.That(UserSettings.Load(dir).MenuBackground.Mode, Is.EqualTo(MenuBackground.Glass), "no file yet: glass, bright = sharp");
                Assert.That(UserSettings.Load(dir).MenuBackground.Glass.Blur.Polarity, Is.EqualTo(MaskPolarity.BrightIsSharp));
                var settings = UserSettings.Load(dir);
                settings.MenuBackground.Mode = MenuBackground.Dim;
                var look = CausticGlassLook.Default;
                look.Blur.Polarity = MaskPolarity.BrightIsBlurred; look.Blur.MaxRadius = 20f; look.Caustics.Speed = .5f;
                settings.MenuBackground.Glass = look;
                settings.Save(dir);
                var back = UserSettings.Load(dir);
                Assert.That(back.MenuBackground.Mode, Is.EqualTo(MenuBackground.Dim));
                Assert.That(back.MenuBackground.Glass, Is.EqualTo(look));
                // a run's command line wins for the run and is not what is saved
                var run = back.WithOverrides(n => n == "menu-background" ? "blur" : null, _ => false);
                Assert.That(run.MenuBackground.Mode, Is.EqualTo(MenuBackground.Blur));
                Assert.That(back.MenuBackground.Mode, Is.EqualTo(MenuBackground.Dim));
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }

        [Test]
        public void TheBackdropFadesInAFifthOfASecondAndFallsBackToBlur()
        {
            Assert.That(PcMenuBackdrop.FadeSeconds, Is.EqualTo(.2f));
            foreach (float rate in new[] { 30f, 60f, 240f })
            {
                float fade = 0; int frames = 0;
                while (fade < 1 && frames < 1000) { fade = PcMenuBackdrop.Step(fade, 1, 1 / rate); frames++; }
                Assert.That(frames / rate, Is.EqualTo(.2f).Within(1.01f / rate), $"opening at {rate} frames a second");
                while (fade > 0 && frames < 2000) { fade = PcMenuBackdrop.Step(fade, 0, 1 / rate); frames++; }
                Assert.That(frames / rate, Is.EqualTo(.4f).Within(2.02f / rate), "and closing");
            }
            Assert.That(PcMenuBackdrop.Ease(0), Is.EqualTo(0f));
            Assert.That(PcMenuBackdrop.Ease(1), Is.EqualTo(1f));
            Assert.That(PcMenuBackdrop.Ease(.5f), Is.EqualTo(.5f));
            // the glass is on only behind a menu that was really opened, and steps aside on a live page
            Assert.That(PcMenuBackdrop.FadeTarget(MenuBackground.Glass, started: true, live: false), Is.EqualTo(1f));
            Assert.That(PcMenuBackdrop.FadeTarget(MenuBackground.Glass, started: false, live: false), Is.EqualTo(0f), "the warm-up's dry run opens nothing");
            Assert.That(PcMenuBackdrop.FadeTarget(MenuBackground.Glass, started: true, live: true), Is.EqualTo(0f));
            Assert.That(PcMenuBackdrop.FadeTarget(MenuBackground.Blur, started: true, live: false), Is.EqualTo(0f));
            Assert.That(PcMenuBackdrop.FadeTarget(MenuBackground.Dim, started: true, live: false), Is.EqualTo(0f));
            Assert.That(PcMenuBackdrop.Resolve(MenuBackground.Glass, true), Is.EqualTo(MenuBackground.Glass));
            Assert.That(PcMenuBackdrop.Resolve(MenuBackground.Glass, false), Is.EqualTo(MenuBackground.Blur), "a device without the glass keeps the still");
            Assert.That(PcMenuBackdrop.Resolve(MenuBackground.Dim, false), Is.EqualTo(MenuBackground.Dim));
            Assert.That(PcMenuBackdrop.Resolve(MenuBackground.Blur, true), Is.EqualTo(MenuBackground.Blur));
        }

        [Test]
        public void ABackdropNeverStartedLeavesTheGlassOff()
        {
            // as the menu's warm-up does: the open menu's tick, with no Start
            var backdrop = new PcMenuBackdrop(new UnityEngine.UIElements.VisualElement());
            try
            {
                int passes = LookPasses.Count;
                for (int i = 0; i < 3; i++) backdrop.Tick(true, false);
                Assert.That(backdrop.GlassTarget, Is.EqualTo(0f));
                Assert.That(backdrop.GlassFade, Is.EqualTo(0f));
                Assert.That(LookPasses.Count, Is.EqualTo(passes), "no pass was added to the world camera");
            }
            finally { backdrop.Dispose(); }
        }

        [Test]
        public void AFeatureAddsARowWithOneCall()
        {
            bool on = false; float size = 2f; int mode = 0, ran = 0;
            int version = DeveloperPage.Version, before = DeveloperPage.Rows.Count;
            var toggle = DeveloperPage.Toggle(Section, "Switch", () => on, v => on = v);
            var number = DeveloperPage.Number(Section, "Size", () => size, v => size = v, 1f, 3f, .5f, "0.0", " px");
            var choice = DeveloperPage.Choice(Section, "Mode", new[] { "A", "B", "C" }, () => mode, v => mode = v);
            var button = DeveloperPage.Button(Section, "Do it", "Run", () => ran++);
            Assert.That(DeveloperPage.Rows.Count, Is.EqualTo(before + 4));
            Assert.That(DeveloperPage.Version, Is.EqualTo(version + 4), "a built menu sees that rows were added");

            Assert.That(toggle.Read(), Is.EqualTo("Off"));
            toggle.Change(1);
            Assert.That(on, Is.True);
            Assert.That(toggle.Read(), Is.EqualTo("On"));
            toggle.Change(-1);
            Assert.That(on, Is.False, "either direction flips a switch");

            Assert.That(number.Read(), Is.EqualTo("2.0 px"));
            number.Change(1); number.Change(1); number.Change(1);
            Assert.That(size, Is.EqualTo(3f), "it stops at the top");
            number.Change(-1);
            Assert.That(size, Is.EqualTo(2.5f));

            choice.Change(-1);
            Assert.That(mode, Is.EqualTo(2), "a list comes round");
            Assert.That(choice.Read(), Is.EqualTo("C"));
            choice.Change(1);
            Assert.That(mode, Is.EqualTo(0));

            Assert.That(button.Read(), Is.EqualTo("Run"));
            button.Change(1); button.Change(-1);
            Assert.That(ran, Is.EqualTo(2));
        }

        [Test]
        public void ASectionsRowsStayTogether()
        {
            DeveloperPage.Toggle(Section, "One", () => false, _ => { });
            DeveloperPage.Toggle(Section + " 2", "Other", () => false, _ => { });
            var late = DeveloperPage.Toggle(Section, "Two", () => false, _ => { });
            int first = -1, other = -1, second = -1;
            for (int i = 0; i < DeveloperPage.Rows.Count; i++)
            {
                var row = DeveloperPage.Rows[i];
                if (row.Section == Section && row.Name == "One") first = i;
                if (row.Section == Section + " 2") other = i;
                if (ReferenceEquals(row, late)) second = i;
            }
            Assert.That(second, Is.EqualTo(first + 1), "added later, shown with its section");
            Assert.That(other, Is.EqualTo(second + 1));
            int version = DeveloperPage.Version;
            DeveloperPage.Remove(Section);
            Assert.That(DeveloperPage.Version, Is.EqualTo(version + 1));
            DeveloperPage.Remove(Section);
            Assert.That(DeveloperPage.Version, Is.EqualTo(version + 1), "nothing to remove is no change");
        }

        [Test]
        public void SteppingStaysOnTheGrid()
        {
            Assert.That(DeveloperPage.Stepped(.35f, 1, 0f, 2f, .05f), Is.EqualTo(.4f).Within(1e-6f));
            Assert.That(DeveloperPage.Stepped(.37f, 1, 0f, 2f, .05f), Is.EqualTo(.4f).Within(1e-6f), "an off-grid value joins the grid");
            Assert.That(DeveloperPage.Stepped(0f, -1, 0f, 2f, .05f), Is.EqualTo(0f));
            Assert.That(DeveloperPage.Stepped(2f, 1, 0f, 2f, .05f), Is.EqualTo(2f));
            float v = 4f;
            for (int i = 0; i < 7; i++) v = DeveloperPage.Stepped(v, 1, 0f, 24f, .5f);
            for (int i = 0; i < 7; i++) v = DeveloperPage.Stepped(v, -1, 0f, 24f, .5f);
            Assert.That(v, Is.EqualTo(4f), "up and back returns exactly");
        }

        [Serializable]
        private sealed class SettingsFile
        {
            public int Other = 3;
            public MenuBackgroundSettings MenuBackground = new MenuBackgroundSettings();
        }

        [Test]
        public void TheMenuBackgroundDefaultsToTheOwnersFirstAsk()
        {
            var settings = new MenuBackgroundSettings();
            Assert.That(settings.Mode, Is.EqualTo(MenuBackground.Glass));
            Assert.That(settings.Custom, Is.False);
            Assert.That(settings.Glass.Blur.Polarity, Is.EqualTo(MaskPolarity.BrightIsSharp));
            Assert.That(settings.Glass, Is.EqualTo(CausticGlassLook.Default));
            Assert.That(CausticGlassLook.Default.Clamped(), Is.EqualTo(CausticGlassLook.Default), "the default is within every limit");
            Assert.That(MenuBackgroundSettings.ModeNames, Is.EqualTo(new[] { "Glass", "Blur", "Dim" }));
        }

        [Test]
        public void TheMenuBackgroundRoundTripsThroughTheSettingsFile()
        {
            var file = new SettingsFile();
            file.MenuBackground.Mode = MenuBackground.Dim;
            var look = CausticGlassLook.Default;
            look.Blur.Polarity = MaskPolarity.BrightIsBlurred;
            look.Blur.MaxRadius = 20f; look.Caustics.Scale = 2.25f; look.Blur.Tint = new Color(.8f, .9f, 1f, 1f);
            file.MenuBackground.Glass = look;
            Assert.That(file.MenuBackground.Custom, Is.True);

            var back = new SettingsFile();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(file), back);
            back.MenuBackground.Clamp();
            Assert.That(back.MenuBackground.Mode, Is.EqualTo(MenuBackground.Dim));
            Assert.That(back.MenuBackground.Custom, Is.True);
            Assert.That(back.MenuBackground.Glass, Is.EqualTo(look));
            Assert.That(back.Other, Is.EqualTo(3));

            // a settings file written before this key existed keeps the defaults
            var old = new SettingsFile();
            JsonUtility.FromJsonOverwrite("{\"Other\":5}", old);
            old.MenuBackground.Clamp();
            Assert.That(old.Other, Is.EqualTo(5));
            Assert.That(old.MenuBackground.Mode, Is.EqualTo(MenuBackground.Glass));
            Assert.That(old.MenuBackground.Glass, Is.EqualTo(CausticGlassLook.Default));
        }

        [Test]
        public void AnUntunedLookFollowsTheBuiltInDefault()
        {
            var settings = new MenuBackgroundSettings();
            var look = settings.Glass;
            look.Blur.MaxRadius += 4f;
            settings.Glass = look;
            Assert.That(settings.Custom, Is.True);
            look.Blur.MaxRadius -= 4f;
            settings.Glass = look;
            Assert.That(settings.Custom, Is.False, "set back to the default by hand: not a custom look");
            look.Caustics.Speed = 1f;
            settings.Glass = look;
            settings.ResetGlass();
            Assert.That(settings.Custom, Is.False);
            Assert.That(settings.Glass, Is.EqualTo(CausticGlassLook.Default));
        }

        [Test]
        public void ADamagedFileIsBroughtBackWithinLimits()
        {
            var settings = new MenuBackgroundSettings { Mode = (MenuBackground)9, Custom = true };
            settings.CustomGlass.Blur.MaxRadius = 1e6f;
            settings.CustomGlass.Blur.MinRadius = float.NaN;
            settings.CustomGlass.Caustics.Scale = -3f;
            settings.CustomGlass.Blur.Polarity = (MaskPolarity)7;
            settings.CustomGlass.Blur.ShowAmount = true;
            settings.CustomGlass.MaskHeight = 0;
            settings.Clamp();
            Assert.That(settings.Mode, Is.EqualTo(MenuBackground.Glass));
            Assert.That(settings.Glass.Blur.MaxRadius, Is.EqualTo(MaskedBlur.MaxRadius));
            Assert.That(settings.Glass.Blur.MinRadius, Is.EqualTo(CausticGlassLook.Default.Blur.MinRadius));
            Assert.That(settings.Glass.Caustics.Scale, Is.EqualTo(.1f));
            Assert.That(settings.Glass.Blur.Polarity, Is.EqualTo(MaskPolarity.BrightIsSharp));
            Assert.That(settings.Glass.Blur.ShowAmount, Is.False, "the tuning view is never a saved look");
            Assert.That(settings.Glass.MaskHeight, Is.EqualTo(16));
        }

        [Test]
        public void TheCommandLineOverridesForOneRun()
        {
            var saved = new MenuBackgroundSettings();
            Func<string, string> none = _ => null;
            Assert.That(saved.WithOverrides(none).Mode, Is.EqualTo(MenuBackground.Glass));
            Assert.That(saved.WithOverrides(n => n == "menu-background" ? "blur" : null).Mode, Is.EqualTo(MenuBackground.Blur));
            Assert.That(saved.WithOverrides(n => n == "menu-background" ? "dim" : null).Mode, Is.EqualTo(MenuBackground.Dim));
            Assert.That(saved.WithOverrides(n => n == "menu-background" ? "nonsense" : null).Mode, Is.EqualTo(MenuBackground.Glass));
            var run = saved.WithOverrides(n => n == "menu-glass-polarity" ? "blurred" : null);
            Assert.That(run.Glass.Blur.Polarity, Is.EqualTo(MaskPolarity.BrightIsBlurred));
            Assert.That(run.Glass.Blur.MaxRadius, Is.EqualTo(CausticGlassLook.Default.Blur.MaxRadius));
            run = saved.WithOverrides(n => n == "menu-glass" ? "{\"Blur\":{\"MaxRadius\":30}}" : null);
            Assert.That(run.Glass.Blur.MaxRadius, Is.EqualTo(30f));
            Assert.That(run.Glass.Caustics.Scale, Is.EqualTo(CausticGlassLook.Default.Caustics.Scale), "what the text leaves out keeps its value");
            Assert.That(saved.Custom, Is.False, "the saved settings are not changed by a run's overrides");
            Assert.That(saved.Glass, Is.EqualTo(CausticGlassLook.Default));
        }

        private static DeveloperPage.Row Row(string name)
        {
            foreach (var row in DeveloperPage.Rows)
                if (row.Section == CausticGlassDeveloperRows.Section && row.Name == name) return row;
            Assert.Fail($"no \"{name}\" row in the menu glass section");
            return null;
        }

        [Test]
        public void TheGlassRowsChangeTheLookLive()
        {
            var settings = new MenuBackgroundSettings();
            int changes = 0;
            CausticGlassDeveloperRows.Register(() => settings, () => changes++);
            foreach (string name in new[] { "Polarity", "Minimum blur", "Maximum blur", "Caustics scale", "Caustics speed",
                "Caustics sharpness", "Caustics contrast", "Refraction", "Chromatic offset", "Tint hue", "Tint strength",
                "Reset to defaults", "Copy as JSON" })
                Row(name);

            Assert.That(Row("Polarity").Read(), Is.EqualTo("Bright = sharp"));
            Row("Polarity").Change(1);
            Assert.That(settings.Glass.Blur.Polarity, Is.EqualTo(MaskPolarity.BrightIsBlurred), "whatever shows the glass reads this next frame");
            Assert.That(Row("Polarity").Read(), Is.EqualTo("Bright = blurred"));
            Assert.That(changes, Is.EqualTo(1));

            Assert.That(Row("Maximum blur").Read(), Is.EqualTo("12 px"));
            Row("Maximum blur").Change(1);
            Assert.That(settings.Glass.Blur.MaxRadius, Is.EqualTo(13f));
            Row("Minimum blur").Change(-1);
            Assert.That(settings.Glass.Blur.MinRadius, Is.EqualTo(3.5f));
            Row("Caustics speed").Change(1);
            Assert.That(settings.Glass.Caustics.Speed, Is.EqualTo(.4f).Within(1e-6f));
            Row("Refraction").Change(1);
            Assert.That(settings.Glass.Blur.Refraction, Is.EqualTo(1f));

            // the tint: a hue and a strength that give the colour back
            Row("Tint strength").Change(1); Row("Tint strength").Change(1);
            for (int i = 0; i < 13; i++) Row("Tint hue").Change(1);
            Assert.That(Row("Tint hue").Read(), Is.EqualTo("195°"));
            Assert.That(CausticGlassDeveloperRows.TintStrength(settings.Glass.Blur.Tint), Is.EqualTo(.1f).Within(1e-3f));
            var tint = settings.Glass.Blur.Tint.gamma; // as seen (the blur's tint is in linear light)
            Assert.That(tint.b, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(tint.r, Is.EqualTo(.9f).Within(1e-3f), "a pale blue");

            Assert.That(settings.Custom, Is.True);
            Row("Reset to defaults").Change(1);
            Assert.That(settings.Custom, Is.False);
            Assert.That(settings.Glass, Is.EqualTo(CausticGlassLook.Default));

            // registering again replaces the rows
            int rows = DeveloperPage.Rows.Count;
            CausticGlassDeveloperRows.Register(() => settings);
            Assert.That(DeveloperPage.Rows.Count, Is.EqualTo(rows));
        }

        [Test]
        public void CopyAsJsonWritesALookThatReadsBack()
        {
            var look = CausticGlassLook.Default;
            look.Blur.MaxRadius = 18f; look.Caustics.Sharpness = .6f; look.Blur.ShowAmount = true;
            UnityEngine.TestTools.LogAssert.Expect(LogType.Log, new System.Text.RegularExpressions.Regex("^ffx menu glass: \\{.*\"MaxRadius\":18"));
            string json = CausticGlassDeveloperRows.Copy(look);
            Assert.That(json, Does.Not.Contain("\n"), "one line, to paste after --menu-glass=");
            var back = CausticGlassLook.FromJson(json, CausticGlassLook.Default);
            look.Blur.ShowAmount = false;
            Assert.That(back, Is.EqualTo(look), "the tuning view is left out");
        }
    }
}
