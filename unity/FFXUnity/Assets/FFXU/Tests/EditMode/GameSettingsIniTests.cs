// FFXU (lane B112, texture-high): GameSetting.ini writer ensures Quality=VQ_CUSTOM and TextureQuality=TQ_HIGH.
#nullable enable
using System;
using System.IO;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class GameSettingsIniTests
    {
        private string _dir = "";

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-ini-test-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (_dir.Length > 0 && Directory.Exists(_dir))
                Directory.Delete(_dir, true);
        }

        [Test]
        public void MissingFileWithLanguageGetsLanguageCustomAndHighTextures()
        {
            Assert.That(GameSettings.SetGameLanguage(_dir, "en"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            Assert.That(File.Exists(ini), Is.True);
            Assert.That(File.Exists(Path.Combine(_dir, ".ffxu-sandbox")), Is.True);
            Assert.That(File.ReadAllText(ini), Is.EqualTo(
                "Language=en\r\nQuality=VQ_CUSTOM\r\nTextureQuality=TQ_HIGH\r\n"));
        }

        [Test]
        public void MissingFileWithoutLanguageGetsCustomAndHighTextures()
        {
            Assert.That(GameSettings.PrepareGameSettings(_dir, ""), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            Assert.That(File.ReadAllText(ini), Is.EqualTo(
                "Quality=VQ_CUSTOM\r\nTextureQuality=TQ_HIGH\r\n"));
        }

        [Test]
        public void ExistingLowFileUpgradesToCustomAndHighWhileKeepingAllOtherLines()
        {
            // Seed a valid sandbox with a typical first-run GameSetting.ini (LF line endings).
            Assert.That(GameSettings.SetGameLanguage(_dir, "jp"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            string original = string.Join("\n", new[]
            {
                "Language=jp",
                "Resolution=1280*720",
                "ScreenMode=SM_WINDOW",
                "Quality=VQ_LOW",
                "Mute=Off",
                "MasterVolume=100",
                "Brightness=50",
                "VSync=Off",
                "Anisotropic=1",
                "Shadow=0",
                "TextureQuality=TQ_LOW",
                "MSAA=0",
                "ColorCorrection=On",
                "PostAA=PAA_OFF",
                "UnSharpMask=Off",
                "HDAO=Off",
                "ffxKeyBinding=1,2,3",
            }) + "\n";
            File.WriteAllText(ini, original);

            // Boot with "Game default" language: keeps Language=jp and every other key, upgrades Quality + TextureQuality.
            Assert.That(GameSettings.PrepareGameSettings(_dir, null), Is.Null);
            string expected = string.Join("\n", new[]
            {
                "Language=jp",
                "Resolution=1280*720",
                "ScreenMode=SM_WINDOW",
                "Quality=VQ_CUSTOM",
                "Mute=Off",
                "MasterVolume=100",
                "Brightness=50",
                "VSync=Off",
                "Anisotropic=1",
                "Shadow=0",
                "TextureQuality=TQ_HIGH",
                "MSAA=0",
                "ColorCorrection=On",
                "PostAA=PAA_OFF",
                "UnSharpMask=Off",
                "HDAO=Off",
                "ffxKeyBinding=1,2,3",
            }) + "\n";
            Assert.That(File.ReadAllText(ini), Is.EqualTo(expected));
        }

        [Test]
        public void ExistingFileWithOnlyLanguageGetsCustomAndHighAddedAndPreservesLineEndings()
        {
            Assert.That(GameSettings.SetGameLanguage(_dir, "en"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            File.WriteAllText(ini, "Language=en\r\nResolution=1920*1080\r\n");

            Assert.That(GameSettings.PrepareGameSettings(_dir, "fr"), Is.Null);
            Assert.That(File.ReadAllText(ini), Is.EqualTo(
                "Language=fr\r\nResolution=1920*1080\r\nQuality=VQ_CUSTOM\r\nTextureQuality=TQ_HIGH\r\n"));
        }

        [Test]
        public void DuplicateAndMixedCaseKeysAreCollapsedToSingleHighEntries()
        {
            Assert.That(GameSettings.SetGameLanguage(_dir, "en"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            File.WriteAllText(ini, "quality=VQ_MEDIUM\nTextureQuality=TQ_LOW\nQuality=VQ_LOW\ntexturequality=TQ_MEDIUM\nShadow=0\n");

            Assert.That(GameSettings.PrepareGameSettings(_dir), Is.Null);
            Assert.That(File.ReadAllText(ini), Is.EqualTo(
                "Quality=VQ_CUSTOM\nTextureQuality=TQ_HIGH\nShadow=0\n"));
        }

        [Test]
        public void NonSandboxFolderIsRefusedWithoutModification()
        {
            Directory.CreateDirectory(_dir);
            string sentinel = Path.Combine(_dir, "not-a-sandbox.txt");
            File.WriteAllText(sentinel, "keep");

            Assert.That(GameSettings.PrepareGameSettings(_dir, "en"), Is.Not.Null);
            Assert.That(File.Exists(GameSettings.GameSettingIni(_dir)), Is.False);
            Assert.That(File.ReadAllText(sentinel), Is.EqualTo("keep"));
        }

        [Test]
        public void InvalidLanguageIsRefusedWithoutCreatingIni()
        {
            Assert.That(GameSettings.SetGameLanguage(_dir, ""), Does.Contain("not a language"));
            Assert.That(GameSettings.SetGameLanguage(_dir, "zz"), Does.Contain("not a language"));
            Assert.That(GameSettings.PrepareGameSettings(_dir, "zz"), Does.Contain("not a language"));
            Assert.That(File.Exists(GameSettings.GameSettingIni(_dir)), Is.False);
        }

        [Test]
        public void ExistingEmptyFileGetsCustomAndHighTextures()
        {
            Assert.That(GameSettings.SetGameLanguage(_dir, "en"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            File.WriteAllText(ini, "");

            Assert.That(GameSettings.PrepareGameSettings(_dir, null), Is.Null);
            Assert.That(File.ReadAllText(ini), Is.EqualTo("Quality=VQ_CUSTOM\nTextureQuality=TQ_HIGH\n"));
        }
    }
}
