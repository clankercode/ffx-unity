#nullable enable
using System;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Arena;
using FFXU.Runtime.UI.Battle.Overdrive;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class LocalizedAssetsTests
    {
        [TestCase(0, "/map/hiku/hiku21/")]
        [TestCase(1, "/map/hiku/hiku22/")]
        [TestCase(2, "/map/hiku/hiku24/")]
        [TestCase(3, "/map/hiku/hiku26/")]
        [TestCase(4, "/map/hiku/hiku23/")]
        [TestCase(5, "/map/hiku/hiku25/")]
        [TestCase(9, "/map/hiku/hiku29/")]
        [TestCase(10, "/map/hiku/hiku28/")]
        [TestCase(11, "/map/hiku/hiku30/")]
        [TestCase(18, "/map/hiku/hiku27/")]
        [TestCase(6, "/map/hiku/hiku21/")]
        [TestCase(0xff, "/map/hiku/hiku21/")]
        public void MapLevelSubstitutesHiku21ForEveryGameLanguage(int language, string expected)
        {
            Assert.That(LocalizedAssets.MapLevel("/map/hiku/hiku21/", language), Is.EqualTo(expected));
        }

        [Test]
        public void MapLevelLeavesNonLocalizedRoomsUntouched()
        {
            string[] rooms =
            {
                "/map/hiku/hiku08/",
                "/map/hiku/hiku20/",
                "/map/bsil/bsil00/",
                "/map/titl/titl00/",
                "/map/titl/titl02/",
                "/btlmap/cdsp/cdsp00_a/",
                "",
            };
            foreach (string room in rooms)
            {
                Assert.That(LocalizedAssets.MapLevel(room, 1), Is.EqualTo(room));
                Assert.That(LocalizedAssets.MapLevel(room, 0), Is.EqualTo(room));
                Assert.That(LocalizedAssets.MapLevel(room, 2), Is.EqualTo(room));
                Assert.That(LocalizedAssets.MapLevel(room, 10), Is.EqualTo(room));
            }
        }

        [Test]
        public void MapLevelPreservesSurroundingPathAndMatchesCaseInsensitively()
        {
            Assert.That(LocalizedAssets.MapLevel("/map/hiku/HIKU21/", 1), Is.EqualTo("/map/hiku/hiku22/"));
            Assert.That(LocalizedAssets.MapLevel("hiku2100", 1), Is.EqualTo("hiku2200"));
        }

        [TestCase(0, "menu")]
        [TestCase(1, "menu_us")]
        [TestCase(2, "menu_fr")]
        [TestCase(3, "menu_es")]
        [TestCase(4, "menu_de")]
        [TestCase(5, "menu_it")]
        [TestCase(9, "menu_kr")]
        [TestCase(10, "menu_ch")]
        [TestCase(11, "menu_ch")]
        [TestCase(0xff, "menu_us")]
        public void MenuFolderAndItemIconsAtlasPathFollowGameLanguage(int language, string expectedFolder)
        {
            Assert.That(LocalizedAssets.MenuFolderForLanguage(language), Is.EqualTo(expectedFolder));
            Assert.That(
                ItemIcons.AtlasPathForLanguage(language),
                Is.EqualTo($"ffx_data/gamedata/ps3data/{expectedFolder}/d3d11/icon.dds.phyre"));
        }

        [TestCase(0, "help")]
        [TestCase(1, "help_us")]
        [TestCase(2, "help_fr")]
        [TestCase(3, "help_es")]
        [TestCase(4, "help_de")]
        [TestCase(5, "help_it")]
        [TestCase(9, "help_kr")]
        [TestCase(10, "help_ch")]
        [TestCase(11, "help_ch")]
        [TestCase(0xff, "help_us")]
        public void HelpDiagramFolderFollowsGameLanguage(int language, string expectedFolder)
        {
            Assert.That(LocalizedAssets.HelpFolderForLanguage(language), Is.EqualTo(expectedFolder));
            Assert.That(HelpDiagramCache.FolderForLanguage(language), Is.EqualTo(expectedFolder));
            Assert.That(
                HelpDiagramCache.ArchivePath(language, 5),
                Is.EqualTo($"ffx_data/gamedata/ps3data/{expectedFolder}/helpgra/d3d11/help5.dds.phyre"));
        }

        [Test]
        public void SlotsTexturePathUsesTexCnOnlyForMagic697And698InChinese()
        {
            Assert.That(SlotsLogic.TexturePath(697, 0, 1), Does.Contain("/magic_0697/tex/d3d11/"));
            Assert.That(SlotsLogic.TexturePath(698, 1, 1), Does.Contain("/magic_0698/tex/d3d11/"));
            Assert.That(SlotsLogic.TexturePath(697, 0, 0), Does.Contain("/magic_0697/tex/d3d11/"));
            Assert.That(SlotsLogic.TexturePath(697, 0, 10), Does.Contain("/magic_0697/tex_cn/d3d11/"));
            Assert.That(SlotsLogic.TexturePath(698, 2, 10), Does.Contain("/magic_0698/tex_cn/d3d11/"));
            Assert.That(SlotsLogic.TexturePath(697, 0, 11), Does.Contain("/magic_0697/tex_cn/d3d11/"));
            Assert.That(SlotsLogic.TexturePath(0, 0, 10), Does.Contain("/magic_0697/tex_cn/d3d11/"));
            Assert.That(SlotsLogic.TexturePath(691, 0, 10), Does.Contain("/magic_0691/tex/d3d11/"));
            Assert.That(SlotsLogic.TexturePath(565, 0, 10), Does.Contain("/magic_0565/tex1/d3d11/"));
        }

        [Test]
        public void SlotsAtlasSameLanguageSheetsTracksChineseTexCnSwitch()
        {
            Assert.That(SlotsAtlas.SameLanguageSheets(697, 1, 698, 1), Is.True);
            Assert.That(SlotsAtlas.SameLanguageSheets(697, 1, 697, 10), Is.False);
            Assert.That(SlotsAtlas.SameLanguageSheets(698, 1, 698, 11), Is.False);
            Assert.That(SlotsAtlas.SameLanguageSheets(697, 10, 698, 11), Is.True);
            Assert.That(SlotsAtlas.SameLanguageSheets(691, 1, 691, 10), Is.True);
            Assert.That(SlotsAtlas.SameLanguageSheets(565, 1, 565, 10), Is.True);
        }

        private static long MinAllocatedBytes(Func<long> measureOnce, int attempts = 5)
        {
            Assert.That(AllocCounter.Available, Is.True, "EditMode requires a working AllocCounter source");
            long best = long.MaxValue;
            for (int i = 0; i < attempts && best > 0; i++)
            {
                long bytes = measureOnce();
                Assert.That(bytes, Is.GreaterThanOrEqualTo(0), "AllocCounter.Since must succeed");
                if (bytes < best) best = bytes;
            }
            return best;
        }

        [Test]
        public void HotPathLookupsAllocateZeroBytes()
        {
            int[] langs = { 0, 1, 2, 3, 4, 5, 9, 10, 11, 18, 6, LocalizedAssets.UnknownLanguage };
            // Warm up JIT and statics before measuring.
            foreach (int lang in langs)
            {
                _ = LocalizedAssets.MapLevel("/map/hiku/hiku21/", lang);
                _ = LocalizedAssets.MapLevel("/map/bsil/bsil00/", lang);
                _ = LocalizedAssets.MenuFolderForLanguage(lang);
                _ = LocalizedAssets.HelpFolderForLanguage(lang);
                _ = LocalizedAssets.UseChineseMagicTextures(697, lang);
            }

            long mapLevelBytes = MinAllocatedBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < langs.Length; i++)
                {
                    int lang = langs[i];
                    _ = LocalizedAssets.MapLevel("/map/hiku/hiku21/", lang);
                    _ = LocalizedAssets.MapLevel("/map/bsil/bsil00/", lang);
                    _ = LocalizedAssets.MenuFolderForLanguage(lang);
                    _ = LocalizedAssets.HelpFolderForLanguage(lang);
                    _ = LocalizedAssets.UseChineseMagicTextures(697, lang);
                }
                return AllocCounter.Since(before);
            });
            Assert.That(mapLevelBytes, Is.EqualTo(0L), "LocalizedAssets hot-path lookups must not allocate");

            var dummy = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var atlas = new SlotsAtlas();
            using var helpCache = new HelpDiagramCache();
            try
            {
                ItemIcons.SetForTest(dummy, null);
                atlas.SetForTest(dummy);
                ItemIcons.Tick();
                atlas.EnsureLoading(697, 1);
                helpCache.TryGetOrRequest(1, 5, out _);

                long uiBytes = MinAllocatedBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 64; i++)
                    {
                        ItemIcons.Tick();
                        atlas.EnsureLoading(697, 1);
                        helpCache.TryGetOrRequest(1, 5, out _);
                    }
                    return AllocCounter.Since(before);
                });
                Assert.That(uiBytes, Is.EqualTo(0L), "ItemIcons.Tick, SlotsAtlas.EnsureLoading, and HelpDiagramCache steady-state calls must not allocate");
            }
            finally
            {
                ItemIcons.ResetForTest();
                atlas.Dispose();
                UnityEngine.Object.DestroyImmediate(dummy);
            }
        }
    }
}
