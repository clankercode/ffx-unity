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
            {
                foreach (var file in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); }
                    catch { }
                }
                Directory.Delete(_dir, true);
            }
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
        public void MissingFileWithoutLanguageGetsDefaultLanguageCustomAndHighTextures()
        {
            Assert.That(GameSettings.PrepareGameSettings(_dir, ""), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            Assert.That(File.ReadAllText(ini), Is.EqualTo(
                "Language=en\r\nQuality=VQ_CUSTOM\r\nTextureQuality=TQ_HIGH\r\n"));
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
                "Language=en\nQuality=VQ_CUSTOM\nTextureQuality=TQ_HIGH\nShadow=0\n"));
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
            Assert.That(File.ReadAllText(ini), Is.EqualTo("Language=en\nQuality=VQ_CUSTOM\nTextureQuality=TQ_HIGH\n"));
        }

        [Test]
        public void InvalidSandboxMarkerIsRefusedWithoutWritingIni()
        {
            Directory.CreateDirectory(_dir);
            string marker = Path.Combine(_dir, ".ffxu-sandbox");
            File.WriteAllText(marker, "not the right magic\n");

            Assert.That(GameSettings.PrepareGameSettings(_dir, "en"), Does.Contain("marker is invalid"));
            Assert.That(File.Exists(GameSettings.GameSettingIni(_dir)), Is.False);
            Assert.That(File.ReadAllText(marker), Is.EqualTo("not the right magic\n"));
        }

        [Test]
        public void SteamGameFolderAndRelativePathsAreRefusedWithoutCreatingFiles()
        {
            string steamDocs = Path.Combine(_dir, "steamapps", "common", "docs");
            Assert.That(GameSettings.PrepareGameSettings(steamDocs, "en"), Does.Contain("isolated"));
            Assert.That(Directory.Exists(steamDocs), Is.False);

            string compatDocs = Path.Combine(_dir, "compatdata", "359870", "docs");
            Assert.That(GameSettings.PrepareGameSettings(compatDocs, "en"), Does.Contain("isolated"));
            Assert.That(Directory.Exists(compatDocs), Is.False);

            string gameDir = Path.Combine(_dir, "game");
            string inGameDocs = Path.Combine(gameDir, "documents");
            Assert.That(GameSettings.PrepareGameSettings(inGameDocs, "en", gameDir), Does.Contain("isolated"));
            Assert.That(Directory.Exists(inGameDocs), Is.False);

            Assert.That(GameSettings.PrepareGameSettings("", "en"), Does.Contain("absolute"));
            Assert.That(GameSettings.PrepareGameSettings("relative/docs", "en"), Does.Contain("absolute"));
            Assert.That(GameSettings.PrepareGameSettings(Path.Combine(_dir, "..", "escape"), "en"), Does.Contain("isolated"));
        }

        [Test]
        public void ReadOnlyIniReturnsErrorAndLeavesFileUnchanged()
        {
            Assert.That(GameSettings.SetGameLanguage(_dir, "en"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            const string original = "Language=en\nQuality=VQ_LOW\nTextureQuality=TQ_LOW\n";
            File.WriteAllText(ini, original);
            File.SetAttributes(ini, FileAttributes.ReadOnly);

            Assert.That(GameSettings.PrepareGameSettings(_dir, "en"), Is.Not.Null);
            Assert.That(File.ReadAllText(ini), Is.EqualTo(original));
        }

        [Test]
        public void LockedIniReturnsErrorAndLeavesFileUnchanged()
        {
            Assert.That(GameSettings.SetGameLanguage(_dir, "en"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            const string original = "Language=en\nQuality=VQ_LOW\nTextureQuality=TQ_LOW\n";
            File.WriteAllText(ini, original);

            using (new FileStream(ini, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(GameSettings.PrepareGameSettings(_dir, "en"), Is.Not.Null);
            }
            Assert.That(File.ReadAllText(ini), Is.EqualTo(original));
        }

        [Test]
        public void BomAndUnknownQualityValuesAreNormalizedWithoutBom()
        {
            Assert.That(GameSettings.SetGameLanguage(_dir, "en"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            var utf8Bom = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            File.WriteAllText(ini, "\uFEFFQuality=VQ_BOGUS\r\nTextureQuality=TQ_UNKNOWN\r\nShadow=0\r\n", utf8Bom);

            Assert.That(GameSettings.PrepareGameSettings(_dir, null), Is.Null);
            byte[] raw = File.ReadAllBytes(ini);
            Assert.That(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF, Is.False);
            Assert.That(System.Text.Encoding.UTF8.GetString(raw), Is.EqualTo(
                "Language=en\r\nQuality=VQ_CUSTOM\r\nTextureQuality=TQ_HIGH\r\nShadow=0\r\n"));
        }

        [Test]
        public void MissingFileWithoutLanguageDefaultsToEnglishSoGameAndFfxuAgree()
        {
            Assert.That(GameSettings.PrepareGameSettings(_dir, ""), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            Assert.That(File.ReadAllText(ini), Does.Contain("Language=en"),
                "a fresh sandbox without --language must not omit Language= and silently boot FFX in Japanese");
        }

        [Test]
        public void ExistingIniWithoutLanguageGetsDefaultLanguageAdded()
        {
            Assert.That(GameSettings.SetGameLanguage(_dir, "en"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            File.WriteAllText(ini, "Resolution=1280*720\nShadow=0\n");

            Assert.That(GameSettings.PrepareGameSettings(_dir, null), Is.Null);
            Assert.That(File.ReadAllText(ini), Does.StartWith("Language=en\n"),
                "an existing GameSetting.ini missing Language= must receive the default language");
        }

        [Test]
        public void MissingFileUsesSetupChoiceFallbackAndExistingLanguageWinsOverFallback()
        {
            Assert.That(GameSettings.PrepareGameSettings(_dir, "", null, "fr"), Is.Null);
            string ini = GameSettings.GameSettingIni(_dir);
            Assert.That(File.ReadAllText(ini), Is.EqualTo(
                "Language=fr\r\nQuality=VQ_CUSTOM\r\nTextureQuality=TQ_HIGH\r\n"));

            // Returning run with Language=fr in GameSetting.ini keeps fr even if fallback is en.
            Assert.That(GameSettings.PrepareGameSettings(_dir, null, null, "en"), Is.Null);
            Assert.That(File.ReadAllText(ini), Does.StartWith("Language=fr\r\n"));

            // Explicit override (e.g. --language=jp) still wins over both existing ini and fallback.
            Assert.That(GameSettings.PrepareGameSettings(_dir, "jp", null, "en"), Is.Null);
            Assert.That(File.ReadAllText(ini), Does.StartWith("Language=jp\r\n"));
        }
    }
}
