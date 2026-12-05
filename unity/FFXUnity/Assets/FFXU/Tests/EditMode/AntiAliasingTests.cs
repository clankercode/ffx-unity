using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Looks.AntiAliasing;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class AntiAliasingTests
    {
        [Test]
        public void ParsesCommandLineTokensAndFallsBackOnUnknown()
        {
            Assert.That(AntiAliasingSettings.TryParse("off", out var m) && m == AntiAliasingMode.Off, Is.True);
            Assert.That(AntiAliasingSettings.TryParse("none", out m) && m == AntiAliasingMode.Off, Is.True);
            Assert.That(AntiAliasingSettings.TryParse("0", out m) && m == AntiAliasingMode.Off, Is.True);
            Assert.That(AntiAliasingSettings.TryParse("FXAA", out m) && m == AntiAliasingMode.Fxaa, Is.True);
            Assert.That(AntiAliasingSettings.TryParse(" smaa ", out m) && m == AntiAliasingMode.Smaa, Is.True);
            Assert.That(AntiAliasingSettings.TryParse("msaa2", out m) && m == AntiAliasingMode.Msaa2x, Is.True);
            Assert.That(AntiAliasingSettings.TryParse("msaa2x", out m) && m == AntiAliasingMode.Msaa2x, Is.True);
            Assert.That(AntiAliasingSettings.TryParse("2x", out m) && m == AntiAliasingMode.Msaa2x, Is.True);
            Assert.That(AntiAliasingSettings.TryParse("msaa4", out m) && m == AntiAliasingMode.Msaa4x, Is.True);
            Assert.That(AntiAliasingSettings.TryParse("MSAA4X", out m) && m == AntiAliasingMode.Msaa4x, Is.True);
            Assert.That(AntiAliasingSettings.TryParse("4x", out m) && m == AntiAliasingMode.Msaa4x, Is.True);

            Assert.That(AntiAliasingSettings.TryParse(null, out _), Is.False);
            Assert.That(AntiAliasingSettings.TryParse("", out _), Is.False);
            Assert.That(AntiAliasingSettings.TryParse("taa", out _), Is.False);
            Assert.That(AntiAliasingSettings.TryParse("msaa8", out _), Is.False);

            Assert.That(AntiAliasingSettings.Parse("unknown", AntiAliasingMode.Smaa), Is.EqualTo(AntiAliasingMode.Smaa));
            Assert.That(AntiAliasingSettings.Parse(null, AntiAliasingMode.Fxaa), Is.EqualTo(AntiAliasingMode.Fxaa));
            Assert.That(AntiAliasingSettings.Parse("msaa4", AntiAliasingMode.Off), Is.EqualTo(AntiAliasingMode.Msaa4x));
        }

        [Test]
        public void ClampsOutOfRangeSettings()
        {
            Assert.That(AntiAliasingSettings.Clamp(-5), Is.EqualTo(0));
            Assert.That(AntiAliasingSettings.Clamp(0), Is.EqualTo(0));
            Assert.That(AntiAliasingSettings.Clamp(2), Is.EqualTo(2));
            Assert.That(AntiAliasingSettings.Clamp(AntiAliasingSettings.MaxMode), Is.EqualTo(AntiAliasingSettings.MaxMode));
            Assert.That(AntiAliasingSettings.Clamp(99), Is.EqualTo(AntiAliasingSettings.MaxMode));
        }

        [Test]
        public void ClassicAlwaysForcesOffAndLabelsReason()
        {
            for (int v = -1; v <= AntiAliasingSettings.MaxMode + 2; v++)
            {
                Assert.That(AntiAliasingSettings.Effective(v, classic: true), Is.EqualTo(AntiAliasingMode.Off), $"classic setting {v}");
                Assert.That(AntiAliasingSettings.Label(v, classic: true, commandLine: false), Is.EqualTo("Off (Classic look)"));
                Assert.That(AntiAliasingSettings.Label(v, classic: true, commandLine: true), Is.EqualTo("Off (Classic look)"));
            }

            Assert.That(AntiAliasingSettings.Effective((int)AntiAliasingMode.Fxaa, classic: false), Is.EqualTo(AntiAliasingMode.Fxaa));
            Assert.That(AntiAliasingSettings.Effective((int)AntiAliasingMode.Smaa, classic: false), Is.EqualTo(AntiAliasingMode.Smaa));
            Assert.That(AntiAliasingSettings.Effective((int)AntiAliasingMode.Msaa2x, classic: false), Is.EqualTo(AntiAliasingMode.Msaa2x));
            Assert.That(AntiAliasingSettings.Effective((int)AntiAliasingMode.Msaa4x, classic: false), Is.EqualTo(AntiAliasingMode.Msaa4x));
            Assert.That(AntiAliasingSettings.Label((int)AntiAliasingMode.Smaa, classic: false, commandLine: false), Is.EqualTo("SMAA"));
            Assert.That(AntiAliasingSettings.Label((int)AntiAliasingMode.Msaa4x, classic: false, commandLine: true), Is.EqualTo("MSAA 4× (this run)"));
        }

        [Test]
        public void SampleCountsAndPostPassFlagsMatchModes()
        {
            Assert.That(AntiAliasingSettings.MsaaSampleCount(AntiAliasingMode.Off), Is.EqualTo(1));
            Assert.That(AntiAliasingSettings.MsaaSampleCount(AntiAliasingMode.Fxaa), Is.EqualTo(1));
            Assert.That(AntiAliasingSettings.MsaaSampleCount(AntiAliasingMode.Smaa), Is.EqualTo(1));
            Assert.That(AntiAliasingSettings.MsaaSampleCount(AntiAliasingMode.Msaa2x), Is.EqualTo(2));
            Assert.That(AntiAliasingSettings.MsaaSampleCount(AntiAliasingMode.Msaa4x), Is.EqualTo(4));

            Assert.That(AntiAliasingSettings.UsesPostPass(AntiAliasingMode.Off), Is.False);
            Assert.That(AntiAliasingSettings.UsesPostPass(AntiAliasingMode.Fxaa), Is.True);
            Assert.That(AntiAliasingSettings.UsesPostPass(AntiAliasingMode.Smaa), Is.True);
            Assert.That(AntiAliasingSettings.UsesPostPass(AntiAliasingMode.Msaa2x), Is.False);
            Assert.That(AntiAliasingSettings.UsesPostPass(AntiAliasingMode.Msaa4x), Is.False);
        }

        [Test]
        public void MsaaSupportGateAndDeviceFallbackProtectDepthPasses()
        {
            Assert.That(AntiAliasingSettings.SupportsMsaa(true, true, UnityEngine.RuntimePlatform.LinuxPlayer), Is.True);
            Assert.That(AntiAliasingSettings.SupportsMsaa(true, true, UnityEngine.RuntimePlatform.WindowsPlayer), Is.True);
            Assert.That(AntiAliasingSettings.SupportsMsaa(false, true, UnityEngine.RuntimePlatform.LinuxPlayer), Is.False);
            Assert.That(AntiAliasingSettings.SupportsMsaa(true, false, UnityEngine.RuntimePlatform.LinuxPlayer), Is.False);
            Assert.That(AntiAliasingSettings.SupportsMsaa(true, true, UnityEngine.RuntimePlatform.OSXPlayer), Is.False);

            Assert.That(AntiAliasingSettings.AvailableModeCount(true), Is.EqualTo(5));
            Assert.That(AntiAliasingSettings.AvailableModeCount(false), Is.EqualTo(3));

            Assert.That(AntiAliasingSettings.ResolveForDevice(AntiAliasingMode.Off, false), Is.EqualTo(AntiAliasingMode.Off));
            Assert.That(AntiAliasingSettings.ResolveForDevice(AntiAliasingMode.Fxaa, false), Is.EqualTo(AntiAliasingMode.Fxaa));
            Assert.That(AntiAliasingSettings.ResolveForDevice(AntiAliasingMode.Smaa, false), Is.EqualTo(AntiAliasingMode.Smaa));
            Assert.That(AntiAliasingSettings.ResolveForDevice(AntiAliasingMode.Msaa2x, false), Is.EqualTo(AntiAliasingMode.Smaa));
            Assert.That(AntiAliasingSettings.ResolveForDevice(AntiAliasingMode.Msaa4x, false), Is.EqualTo(AntiAliasingMode.Smaa));
            Assert.That(AntiAliasingSettings.ResolveForDevice(AntiAliasingMode.Msaa4x, true), Is.EqualTo(AntiAliasingMode.Msaa4x));

            Assert.That(AntiAliasingSettings.Label((int)AntiAliasingMode.Msaa4x, classic: false, commandLine: false, msaaSupported: false),
                Is.EqualTo("SMAA (MSAA unavailable)"));

            // Stepping on a non-MSAA backend starts from the resolved index (SMAA = 2), never raw 3/4.
            Assert.That(AntiAliasingSettings.Step((int)AntiAliasingMode.Msaa2x, +1, msaaSupported: false), Is.EqualTo((int)AntiAliasingMode.Off));
            Assert.That(AntiAliasingSettings.Step((int)AntiAliasingMode.Msaa2x, -1, msaaSupported: false), Is.EqualTo((int)AntiAliasingMode.Fxaa));
            Assert.That(AntiAliasingSettings.Step((int)AntiAliasingMode.Msaa4x, +1, msaaSupported: false), Is.EqualTo((int)AntiAliasingMode.Off));
            Assert.That(AntiAliasingSettings.Step((int)AntiAliasingMode.Msaa4x, -1, msaaSupported: false), Is.EqualTo((int)AntiAliasingMode.Fxaa));
            Assert.That(AntiAliasingSettings.Step((int)AntiAliasingMode.Msaa4x, +1, msaaSupported: true), Is.EqualTo((int)AntiAliasingMode.Off));
            Assert.That(AntiAliasingSettings.Step((int)AntiAliasingMode.Off, -1, msaaSupported: true), Is.EqualTo((int)AntiAliasingMode.Msaa4x));
        }

        [Test]
        public void UserSettingsPersistsClampsAndOverridesAntiAliasing()
        {
            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                // Fresh load gets the default Remastered mode.
                var fresh = UserSettings.Load(dir);
                Assert.That(fresh.AntiAliasing, Is.EqualTo((int)AntiAliasingSettings.DefaultMode));

                // Save and reload a specific choice.
                fresh.AntiAliasing = (int)AntiAliasingMode.Msaa4x;
                fresh.Save(dir);
                var reloaded = UserSettings.Load(dir);
                Assert.That(reloaded.AntiAliasing, Is.EqualTo((int)AntiAliasingMode.Msaa4x));

                // Command-line override wins for the run without mutating saved preferences.
                var run = reloaded.WithOverrides(name => name == "aa" ? "fxaa" : null, _ => false);
                Assert.That(run.AntiAliasing, Is.EqualTo((int)AntiAliasingMode.Fxaa));
                Assert.That(reloaded.AntiAliasing, Is.EqualTo((int)AntiAliasingMode.Msaa4x));

                // Invalid command-line token keeps the saved value.
                var invalid = reloaded.WithOverrides(name => name == "aa" ? "bogus" : null, _ => false);
                Assert.That(invalid.AntiAliasing, Is.EqualTo((int)AntiAliasingMode.Msaa4x));

                // Out-of-range serialized value is clamped on load.
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"AntiAliasing\":99,\"AntiAliasingVersion\":1}");
                Assert.That(UserSettings.Load(dir).AntiAliasing, Is.EqualTo(AntiAliasingSettings.MaxMode));

                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"AntiAliasing\":-4,\"AntiAliasingVersion\":1}");
                Assert.That(UserSettings.Load(dir).AntiAliasing, Is.EqualTo(0));

                // A file saved before B63 (the dead row: every file holds AntiAliasing 0, no version) gets the
                // default once; Off chosen after B63 (version 1) is kept, and the move survives a save.
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"AntiAliasing\":0,\"FrameLimit\":60}");
                var old = UserSettings.Load(dir);
                Assert.That(old.AntiAliasing, Is.EqualTo((int)AntiAliasingSettings.DefaultMode));
                Assert.That(old.AntiAliasingVersion, Is.EqualTo(1));
                Assert.That(old.FrameLimit, Is.EqualTo(60));
                old.AntiAliasing = (int)AntiAliasingMode.Off;
                old.Save(dir);
                Assert.That(UserSettings.Load(dir).AntiAliasing, Is.EqualTo((int)AntiAliasingMode.Off));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
