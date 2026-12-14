#nullable enable
using System;

namespace FFXU.Runtime
{
    /// <summary>
    /// Single source of truth for FFX's language-dependent visual assets, matching <c>FFX.exe</c>'s
    /// <c>TOGetFFXLang</c> (<see cref="FFXU.Api.WorldState.Language"/>) rules:
    /// <list type="bullet">
    /// <item>Field map substitution (<c>graphicFieldMapLoad</c>, <c>0x00640260</c>): rewrites <c>hiku21</c> to
    /// <c>hiku21..hiku30</c> per language while <c>World.Level</c> stays <c>/map/hiku/hiku21/</c>.</item>
    /// <item>Menu texture folder (<c>TOGetShapTextureName</c>, <c>0x008ac8c0</c>): <c>menu</c>, <c>menu_us</c>,
    /// <c>menu_fr</c>, <c>menu_es</c>, <c>menu_de</c>, <c>menu_it</c>, <c>menu_kr</c>, <c>menu_ch</c>.</item>
    /// <item>Help diagram folder (<c>getSa_MenuTextureName</c>, <c>0x00774ae0</c>): <c>help</c>, <c>help_us</c>,
    /// <c>help_fr</c>, <c>help_es</c>, <c>help_de</c>, <c>help_it</c>, <c>help_kr</c>, <c>help_ch</c>.</item>
    /// <item>Slots reel magic texture folder (<c>graphicDrawUIElementAfterSet</c>, <c>0x00906420</c>):
    /// <c>tex_cn</c> for <c>magic_0697</c>/<c>magic_0698</c> in Chinese (languages 10 and 11), <c>tex</c> otherwise.</item>
    /// </list>
    /// When the user leaves Text Language on "the game's default", <c>World.Language</c> carries what the game itself
    /// chose, so every caller automatically follows the game's active language.
    /// </summary>
    internal static class LocalizedAssets
    {
        /// <summary>Sentinel reported by <c>World.Language</c> before <c>g_LocalizationManager</c> is initialised.</summary>
        internal const int UnknownLanguage = 0xff;

        /// <summary>
        /// Resolves the archive level path for a map's 3D/2D models and texture animations given the live game's
        /// <paramref name="language"/> (<c>World.Language</c> / <c>TOGetFFXLang</c>).
        /// Matches <c>graphicFieldMapLoad</c> (<c>0x00640260</c>): <c>hiku21</c> becomes <c>hiku22..hiku30</c>
        /// depending on language, while all other levels are returned unchanged.
        /// </summary>
        internal static string MapLevel(string level, int language)
        {
            if (string.IsNullOrEmpty(level)) return level ?? "";
            // Zero-allocation fast path for the canonical live World.Level called every frame by StateView3D.
            if (string.Equals(level, "/map/hiku/hiku21/", StringComparison.Ordinal))
                return Hiku21LevelForLanguage(language);
            int idx = level.IndexOf("hiku21", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return level;
            string replacement = Hiku21NameForLanguage(language);
            if (string.Equals(replacement, "hiku21", StringComparison.Ordinal)) return level;
            return level.Substring(0, idx) + replacement + level.Substring(idx + 6);
        }

        private static string Hiku21LevelForLanguage(int language) => language switch
        {
            0 => "/map/hiku/hiku21/",
            1 => "/map/hiku/hiku22/",
            2 => "/map/hiku/hiku24/",
            3 => "/map/hiku/hiku26/",
            4 => "/map/hiku/hiku23/",
            5 => "/map/hiku/hiku25/",
            9 => "/map/hiku/hiku29/",
            10 => "/map/hiku/hiku28/",
            11 => "/map/hiku/hiku30/",
            18 => "/map/hiku/hiku27/",
            _ => "/map/hiku/hiku21/",
        };

        /// <summary>
        /// The 6-byte replacement for <c>"hiku21"</c> from <c>FFX.exe</c>'s <c>graphicFieldMapLoad</c> jump table
        /// (<c>0x00640394</c> + <c>HIKU_NAMES</c>): 0 Japanese (<c>hiku21</c>), 1 English (<c>hiku22</c>),
        /// 2 French (<c>hiku24</c>), 3 Spanish (<c>hiku26</c>), 4 German (<c>hiku23</c>), 5 Italian (<c>hiku25</c>),
        /// 9 Korean (<c>hiku29</c>), 10 Traditional Chinese (<c>hiku28</c>), 11 Simplified Chinese (<c>hiku30</c>),
        /// 18 (<c>hiku27</c>); any other value keeps <c>hiku21</c>.
        /// </summary>
        internal static string Hiku21NameForLanguage(int language) => language switch
        {
            0 => "hiku21",
            1 => "hiku22",
            2 => "hiku24",
            3 => "hiku26",
            4 => "hiku23",
            5 => "hiku25",
            9 => "hiku29",
            10 => "hiku28",
            11 => "hiku30",
            18 => "hiku27",
            _ => "hiku21",
        };

        /// <summary>
        /// Maps FFX's <c>World.Language</c> byte to the <c>ps3data</c> menu texture folder used by
        /// <c>TOGetShapTextureName</c> (<c>0x008ac8c0</c>).
        /// </summary>
        internal static string MenuFolderForLanguage(int language) => language switch
        {
            0 => "menu",
            1 => "menu_us",
            2 => "menu_fr",
            3 => "menu_es",
            4 => "menu_de",
            5 => "menu_it",
            9 => "menu_kr",
            10 => "menu_ch",
            11 => "menu_ch",
            _ => "menu_us",
        };

        /// <summary>
        /// Maps FFX's <c>World.Language</c> byte to the <c>ps3data</c> help diagram folder used by
        /// <c>getSa_MenuTextureName</c> (<c>0x00774ae0</c>).
        /// </summary>
        internal static string HelpFolderForLanguage(int language) => language switch
        {
            0 => "help",
            1 => "help_us",
            2 => "help_fr",
            3 => "help_es",
            4 => "help_de",
            5 => "help_it",
            9 => "help_kr",
            10 => "help_ch",
            11 => "help_ch",
            _ => "help_us",
        };

        /// <summary>
        /// True when <paramref name="magicId"/> uses the Chinese <c>tex_cn/</c> folder under
        /// <paramref name="language"/> (<c>graphicDrawUIElementAfterSet</c>, <c>0x00906420</c>:
        /// <c>magic_0697</c> and <c>magic_0698</c> in Chinese).
        /// </summary>
        internal static bool UseChineseMagicTextures(int magicId, int language) =>
            (magicId == 697 || magicId == 698) && (language == 10 || language == 11);
    }
}
