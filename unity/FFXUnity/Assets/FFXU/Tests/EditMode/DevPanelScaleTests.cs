// FFXU (lane B101, dev-panel-scale): EditMode tests for the developer panel scale rule, setting, and Developer page row.
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class DevPanelScaleTests
    {
        [TearDown]
        public void RemoveDeveloperRow() => DeveloperPage.Remove(DevPanelScale.Section);

        [Test]
        public void BaseScaleMatches060At1080pAndGrowsSlowlyWithHeight()
        {
            Assert.That(DevPanelScale.BaseScale(1280, 720), Is.EqualTo(1f).Within(1e-5f), "720p keeps 1.0");
            Assert.That(DevPanelScale.BaseScale(1920, 1080), Is.EqualTo(1f).Within(1e-5f), "1080p keeps 1.0");

            float at2580 = DevPanelScale.BaseScale(2580, 1343);
            Assert.That(at2580, Is.EqualTo(Mathf.Sqrt(1343f / 1080f)).Within(1e-5f));
            Assert.That(at2580, Is.InRange(1.05f, 1.15f), "2580x1343 is about 1.1");

            float at1440 = DevPanelScale.BaseScale(2560, 1440);
            Assert.That(at1440, Is.LessThanOrEqualTo(1.25f), "1440p never exceeds 1.25");
            Assert.That(at1440, Is.GreaterThan(1f));

            float at4k = DevPanelScale.BaseScale(3840, 2160);
            Assert.That(at4k, Is.LessThanOrEqualTo(1.5f), "4K never exceeds 1.5");
            Assert.That(at4k, Is.EqualTo(Mathf.Sqrt(2f)).Within(1e-5f));

            Assert.That(DevPanelScale.BaseScale(7680, 4320), Is.EqualTo(DevPanelScale.MaxBaseScale).Within(1e-5f));
            Assert.That(DevPanelScale.BaseScale(0, 0), Is.EqualTo(1f));
            Assert.That(DevPanelScale.BaseScale(1920, -100), Is.EqualTo(1f));
        }

        [Test]
        public void SettingMultiplierScalesTheBaseScaleAndClampsInvalidValues()
        {
            foreach (float mult in DevPanelScale.Multipliers)
            {
                Assert.That(DevPanelScale.For(1920, 1080, mult), Is.EqualTo(mult).Within(1e-5f));
                Assert.That(DevPanelScale.For(2580, 1343, mult),
                    Is.EqualTo(DevPanelScale.BaseScale(2580, 1343) * mult).Within(1e-5f));
                Assert.That(DevPanelScale.For(3840, 2160, mult),
                    Is.EqualTo(DevPanelScale.BaseScale(3840, 2160) * mult).Within(1e-5f));
            }
            Assert.That(DevPanelScale.ClampMultiplier(float.NaN), Is.EqualTo(1f));
            Assert.That(DevPanelScale.ClampMultiplier(float.PositiveInfinity), Is.EqualTo(1f));
            Assert.That(DevPanelScale.ClampMultiplier(0f), Is.EqualTo(1f));
            Assert.That(DevPanelScale.ClampMultiplier(-1f), Is.EqualTo(1f));
            Assert.That(DevPanelScale.ClampMultiplier(0.2f), Is.EqualTo(0.75f));
            Assert.That(DevPanelScale.ClampMultiplier(3f), Is.EqualTo(1.5f));
        }

        [Test]
        public void CommandLineParsingAndUserSettingsRoundTrip()
        {
            Assert.That(DevPanelScale.ParseMultiplier("75%"), Is.EqualTo(0.75f));
            Assert.That(DevPanelScale.ParseMultiplier("100%"), Is.EqualTo(1f));
            Assert.That(DevPanelScale.ParseMultiplier("125%"), Is.EqualTo(1.25f));
            Assert.That(DevPanelScale.ParseMultiplier("150%"), Is.EqualTo(1.5f));
            Assert.That(DevPanelScale.ParseMultiplier("0.75"), Is.EqualTo(0.75f));
            Assert.That(DevPanelScale.ParseMultiplier("1.25"), Is.EqualTo(1.25f));
            Assert.That(DevPanelScale.ParseMultiplier("125"), Is.EqualTo(1.25f));
            Assert.That(DevPanelScale.ParseMultiplier("200%"), Is.EqualTo(1.5f));
            Assert.That(DevPanelScale.ParseMultiplier(""), Is.Null);
            Assert.That(DevPanelScale.ParseMultiplier("bogus"), Is.Null);

            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                // Missing field in an older settings.json keeps default 1.0
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"FrameLimit\":60}");
                Assert.That(UserSettings.Load(dir).DeveloperPanelScale, Is.EqualTo(1f));

                var saved = UserSettings.Load(dir);
                saved.DeveloperPanelScale = 1.25f;
                saved.Save(dir);
                var reloaded = UserSettings.Load(dir);
                Assert.That(reloaded.DeveloperPanelScale, Is.EqualTo(1.25f));

                var overridden = reloaded.WithOverrides(k => k == "dev-panel-scale" ? "75%" : null, _ => false);
                Assert.That(overridden.DeveloperPanelScale, Is.EqualTo(0.75f));
                Assert.That(reloaded.DeveloperPanelScale, Is.EqualTo(1.25f), "command line never mutates saved settings");
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void DeveloperPageRowStepsThroughSizesAndHonorsCommandLineOverride()
        {
            var prefs = new UserSettings();
            int changes = 0;
            DevPanelScale.RegisterDeveloperRow(() => prefs, () => changes++);

            DeveloperPage.Row row = null;
            foreach (var r in DeveloperPage.Rows)
                if (r.Section == DevPanelScale.Section && r.Name == DevPanelScale.RowName) row = r;
            Assert.That(row, Is.Not.Null);
            Assert.That(row.Read(), Is.EqualTo("100%"));

            row.Change(1);
            Assert.That(prefs.DeveloperPanelScale, Is.EqualTo(1.25f));
            Assert.That(row.Read(), Is.EqualTo("125%"));

            row.Change(1);
            Assert.That(prefs.DeveloperPanelScale, Is.EqualTo(1.5f));
            Assert.That(row.Read(), Is.EqualTo("150%"));

            row.Change(1);
            Assert.That(prefs.DeveloperPanelScale, Is.EqualTo(0.75f));
            Assert.That(row.Read(), Is.EqualTo("75%"));

            row.Change(-1);
            Assert.That(prefs.DeveloperPanelScale, Is.EqualTo(1.5f));
            Assert.That(changes, Is.EqualTo(4));

            // Command-line override locks the row and shows it
            DevPanelScale.RegisterDeveloperRow(() => prefs, () => changes++, commandLineOverride: 0.75f);
            row = null;
            foreach (var r in DeveloperPage.Rows)
                if (r.Section == DevPanelScale.Section && r.Name == DevPanelScale.RowName) row = r;
            Assert.That(row, Is.Not.Null);
            Assert.That(row.Read(), Is.EqualTo("75%  (command line)"));
            row.Change(1);
            Assert.That(prefs.DeveloperPanelScale, Is.EqualTo(1.5f), "command-line override leaves saved value untouched");
            Assert.That(changes, Is.EqualTo(4));
        }

        [Test]
        public void ApplySetsConstantPixelSizeAndSafeAreaPreservesAspect()
        {
            var panel = ScriptableObject.CreateInstance<PanelSettings>();
            try
            {
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                DevPanelScale.Apply(panel, 2580, 1343, 1.25f);
                Assert.That(panel.scaleMode, Is.EqualTo(PanelScaleMode.ConstantPixelSize));
                Assert.That(panel.scale, Is.EqualTo(DevPanelScale.For(2580, 1343, 1.25f)).Within(1e-5f));

                // Ultrawide 32:9 (3840x1080) safe area in ConstantPixelSize panel units clamps to 21:9 centered
                // (lane B84: under the 21:9 box UI layout; the default Full width spans the window)
                float s = DevPanelScale.For(3840, 1080, 1f);
                var safe = SafeArea.Fit(3840f / s, 1080f / s, UiLayout.Box21x9);
                var full = SafeArea.Fit(3840f / s, 1080f / s, UiLayout.FullWidth);
                Assert.That(full.width, Is.EqualTo(3840f / s).Within(1e-3f));
                Assert.That(safe.width / safe.height, Is.EqualTo(21f / 9f).Within(1e-4f));
                Assert.That(safe.x, Is.GreaterThan(0f));
                Assert.That(safe.x + safe.width / 2f, Is.EqualTo(3840f / s / 2f).Within(1e-3f));
            }
            finally { UnityEngine.Object.DestroyImmediate(panel); }
        }
    }
}
