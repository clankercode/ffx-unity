using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace FFXU.Tests
{
    // Lane B450 exe-icon: the project's application icon must stay wired for every platform. Unity derives
    // the Windows exe's icon resources, the macOS .app icns and the Linux player's window/taskbar icon
    // (FFXUnity_Data/Resources/UnityPlayer.png) from the default icon (NamedBuildTarget.Unknown), so these
    // checks read that one setting plus the texture's importer settings rather than per-platform copies.
    public sealed class AppIconTests
    {
        private const string IconPath = "Assets/FFXU/Branding/FFXUIcon.png";

        private static TextureImporter IconImporter()
        {
            var importer = AssetImporter.GetAtPath(IconPath) as TextureImporter;
            Assert.That(importer, Is.Not.Null, $"{IconPath} must exist and import as a TextureImporter");
            return importer;
        }

        [Test]
        public void DefaultIconIsSetAndPointsAtFfxuIcon()
        {
            Texture2D[] icons = PlayerSettings.GetIcons(NamedBuildTarget.Unknown, IconKind.Application);
            Assert.That(icons, Is.Not.Empty, "no default icon is set (Player Settings > Icon > Default)");
            Assert.That(icons[0], Is.Not.Null, "the default icon slot is empty");
            Assert.That(AssetDatabase.GetAssetPath(icons[0]), Is.EqualTo(IconPath),
                "the default icon must be Assets/FFXU/Branding/FFXUIcon.png");
        }

        [Test]
        public void StandaloneSmallSlotsUseTheSmallMaster()
        {
            const string smallPath = "Assets/FFXU/Branding/FFXUIconSmall.png";
            int[] sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Application);
            Texture2D[] icons = PlayerSettings.GetIcons(NamedBuildTarget.Standalone, IconKind.Application);
            Assert.That(icons.Length, Is.EqualTo(sizes.Length));
            int checkedSlots = 0;
            for (int i = 0; i < sizes.Length; i++)
            {
                string expected = sizes[i] <= 48 ? smallPath : IconPath;
                if (sizes[i] <= 48) checkedSlots++;
                Assert.That(icons[i], Is.Not.Null, $"Standalone {sizes[i]} px slot is empty");
                Assert.That(AssetDatabase.GetAssetPath(icons[i]), Is.EqualTo(expected),
                    $"Standalone {sizes[i]} px slot must use {expected} (an empty slot falls back to the small master)");
            }
            Assert.That(checkedSlots, Is.GreaterThan(0), "no Standalone slot of 48 px or less was found");
            Assert.That(AssetDatabase.LoadAssetAtPath<Texture2D>(smallPath).width, Is.GreaterThanOrEqualTo(256));
        }

        [Test]
        public void IconTextureIsAtLeast256Px()
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            Assert.That(texture, Is.Not.Null, $"{IconPath} is not a texture in the project");
            Assert.That(texture.width, Is.GreaterThanOrEqualTo(256), $"icon width {texture.width} < 256");
            Assert.That(texture.height, Is.GreaterThanOrEqualTo(256), $"icon height {texture.height} < 256");
        }

        [Test]
        public void IconImportsUncompressedWithMipmapsAndAlpha()
        {
            TextureImporter importer = IconImporter();
            Assert.That(importer.textureType, Is.EqualTo(TextureImporterType.Default),
                "the icon must import as a plain texture (not a sprite)");
            Assert.That(importer.mipmapEnabled, Is.True,
                "the platforms build 16-256 px icons from this texture; mips keep the small sizes sharp");
            Assert.That(importer.alphaIsTransparency, Is.True,
                "the icon is square with a transparent background; alpha must not be crushed");
            TextureImporterSettings settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            Assert.That(settings.readable, Is.False, "the icon is never sampled by code; keep it unreadable");
            TextureImporterPlatformSettings platform = importer.GetDefaultPlatformTextureSettings();
            Assert.That(platform.maxTextureSize, Is.GreaterThanOrEqualTo(1024),
                "the source is 1024 px; do not import it smaller");
            Assert.That(platform.textureCompression, Is.EqualTo(TextureImporterCompression.Uncompressed),
                "compression artefacts would show in the 16-48 px platform icons");
        }
    }
}
