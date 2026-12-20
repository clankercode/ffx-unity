// FFXU (lane B572, airship-map-fixes, item 5): mods follow the destination the player is looking at. Under FFXU's
// airship screen (Glass or Minimal) the board holds the game's hidden list cursor still, so ffxu.progress.navmap()
// once named that row while the player browsed ours; the screen now publishes its cursor (AirshipMapSelection) and the
// host lays it over the game's record. "The game's" list publishes nothing: the game's cursor stands. And the
// Completionist card sits clear of our Destination panel and look chip in both looks.
using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Modding;
using FFXU.Runtime.AirshipMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [Test]
        public void CompletionistNavCardFollowsOurAirshipSelectorNotTheGamesHiddenRow()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            try
            {
                svc.NavActive = true;
                svc.SetNav(3, 24, 9, 263); // the game's hidden list cursor, held still on the Thunder Plains row
                AirshipMapSelection.Publish(2, 25, 2); // our cursor: Besaid Island
                EnterNavMap(host);
                Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
                Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Besaid Island"),
                    "the card names the row under OUR cursor, not the game's hidden row (Thunder Plains)");

                AirshipMapSelection.Publish(20, 25, 13); // the player moves our cursor to the Calm Lands
                host.Fire(ModEvent.Update);
                Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Calm Lands"), "the card follows our cursor");
                Assert.That(Texts(mod.OpenWindows[0]), Does.Contain("Dark Yojimbo"), "with the Calm Lands' to-dos");

                AirshipMapSelection.Clear(); // our screen shut ("The game's" list never publishes)
                host.Fire(ModEvent.Update);
                Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Thunder Plains"), "the game's cursor again");
            }
            finally
            {
                AirshipMapSelection.Clear();
            }
        }

        [Test]
        public void CompletionistNavmapKeepsItsFieldsUnderOurSelector()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            try
            {
                svc.NavActive = true;
                svc.SetNav(3, 24, 9, 263);
                AirshipMapSelection.Publish(5, 25, 22); // Besaid Falls, a far destination
                EnterNavMap(host);
                // every field the API documents, from our selection, the map from the destination's landing room
                var nav = new byte[ModHost.CompletionNavMapBytes];
                Assert.That(svc.ReadNavMap(nav), Is.True);
                Assert.That(AirshipMapSelection.Overlay(nav), Is.True);
                Assert.That(BitConverter.ToInt32(nav, 4), Is.EqualTo(5), "row");
                Assert.That(BitConverter.ToInt32(nav, 8), Is.EqualTo(24), "last_row");
                Assert.That(BitConverter.ToInt32(nav, 12), Is.EqualTo(22), "destination");
                Assert.That(BitConverter.ToInt32(nav, 16), Is.EqualTo(NavMapDestinations.Map(22)), "map");
                Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Besaid Falls"));
            }
            finally
            {
                AirshipMapSelection.Clear();
            }
        }

        [Test]
        public void CompletionistNavmapSelectionNeverOpensAShutNavMap()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            try
            {
                svc.NavActive = false; // the game's NavMap is not open
                AirshipMapSelection.Publish(2, 25, 2);
                EnterNavMap(host);
                Assert.That(mod.OpenWindows, Is.Empty, "a selection alone never makes a shut NavMap read as open");

                var shut = new byte[ModHost.CompletionNavMapBytes]; // u32 active = 0
                Assert.That(AirshipMapSelection.Overlay(shut), Is.False);
                Assert.That(shut, Is.All.EqualTo((byte)0), "a shut record stays as the game wrote it");
                Assert.That(AirshipMapSelection.Overlay(new byte[8]), Is.False, "a short record is left alone");
            }
            finally
            {
                AirshipMapSelection.Clear();
            }
        }

        [Test]
        public void CompletionistNavmapSelectionRefusesRowsOutOfRange()
        {
            try
            {
                AirshipMapSelection.Publish(2, 25, 2);
                Assert.That(AirshipMapSelection.Active, Is.True);
                AirshipMapSelection.Publish(25, 25, 2); // past the last row
                Assert.That(AirshipMapSelection.Active, Is.False, "no half-true answer");
                AirshipMapSelection.Publish(-1, 25, 2);
                Assert.That(AirshipMapSelection.Active, Is.False);
                AirshipMapSelection.Publish(0, 25, 27); // not a destination id
                Assert.That(AirshipMapSelection.Active, Is.False);
                var rec = new byte[ModHost.CompletionNavMapBytes];
                BitConverter.GetBytes(1).CopyTo(rec, 0);
                BitConverter.GetBytes(3).CopyTo(rec, 4);
                Assert.That(AirshipMapSelection.Overlay(rec), Is.False, "nothing published: the game's row stands");
                Assert.That(BitConverter.ToInt32(rec, 4), Is.EqualTo(3));
            }
            finally
            {
                AirshipMapSelection.Clear();
            }
        }

        [Test]
        public void CompletionistBoardScreenPublishesItsCursorAndClearsItOnClose()
        {
            string src = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "AirshipMap", "Look",
                "AirshipUiBoardScreen.cs"));
            string close = B572Between(src, "public void Close()", "private void Update()");
            Assert.That(close, Does.Contain("AirshipMapSelection.Clear()"), "a shut screen publishes nothing");
            string update = B572Between(src, "private void Update()", "private void PublishSelection()");
            Assert.That(update, Does.Contain("PublishSelection()"), "each frame the screen is open");
            Assert.That(B572Between(src, "public bool OpenLive()", "private AirshipUiScreen Make("), Does.Contain("PublishSelection()"),
                "from the first frame the screen opens");
            Assert.That(B572Between(src, "private void OnDestroy()", "public bool OpenLive()"), Does.Contain("AirshipMapSelection.Clear()"));
            string api = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Modding", "ModHost.Api49.cs"));
            Assert.That(B572Between(api, "private DynValue ProgressNavMapCall", "long stamp ="), Does.Contain("AirshipMapSelection.Overlay("),
                "the mod read lays our selection over the game's record before it builds the stamp");
        }

        /// <summary>
        /// The card is bottom right in mod units (1280x720 reference, expanded: 720 tall at 16:9 and wider, 960 at 4:3).
        /// FFXU's airship screen is 1080 tall in its own units. Its Destination panel's top edge, from the bottom:
        /// Glass 42 + 156 + 8 = 206, Minimal 186; the look chip's bottom edge from the top: 44 + 38 + 8 = 90. The card
        /// keeps its bottom above the panel and its top under the chip at every aspect from 4:3 to 32:9.
        /// </summary>
        [Test]
        public void CompletionistNavCardSitsClearOfOurDestinationPanelAndChip()
        {
            string lua = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "mods", "completionist", "main.lua"));
            float navY = LuaNumber(lua, "NAV_Y"), maxH = LuaNumber(lua, "NAV_MAX_HEIGHT");
            string takes = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "AirshipMap", "Look",
                "AirshipUiTakes.cs"));
            // tripwires: the numbers below are these lines'
            Assert.That(takes, Does.Contain("const float rw = 486f, rh = 156f;"));
            Assert.That(takes, Does.Contain("CoverRight(44f, 42f, rw + 8f, rh + 8f);"));
            Assert.That(takes, Does.Contain("CoverRight(0f, 0f, 474f, 186f);"));
            string extras = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "AirshipMap", "Look",
                "AirshipUiExtras.cs"));
            Assert.That(extras, Does.Contain("const float w = 236f, h = 38f, right = 48f, top = 44f;"));
            const float panelGlass = 42f + 156f + 8f, panelMinimal = 186f, chipBottom = 44f + 38f + 8f;

            foreach (float aspect in new[] { 4f / 3f, 16f / 10f, 16f / 9f, 21f / 9f, 32f / 9f })
            {
                // screen 1080 px tall; the mod panel's scale is min(w/1280, h/720) (Expand), the airship's h/1080
                float w = 1080f * aspect, modScale = Mathf.Min(w / 1280f, 1080f / 720f);
                float modH = 1080f / modScale;
                float toMod = 1f / modScale; // one airship unit (one pixel at 1080) in mod units
                float cardBottom = -navY, cardTop = -navY + maxH; // from the panel's bottom, mod units
                Assert.That(cardBottom, Is.GreaterThan(panelGlass * toMod + 4f), $"{aspect:0.00}: above Glass's panel");
                Assert.That(cardBottom, Is.GreaterThan(panelMinimal * toMod + 4f), $"{aspect:0.00}: above Minimal's panel");
                Assert.That(modH - cardTop, Is.GreaterThan(chipBottom * toMod), $"{aspect:0.00}: under the look chip");
            }
        }

        /// <summary>
        /// Item 6: an arena whose fiends lie in areas 6 (Calm Lands), 9 (the Cavern, reached from the Calm Lands
        /// row), 12 (Kilika), 13 (Inside Sin) and 2 (Besaid), at the keeper grid's own ids (devsave 108's live
        /// census names them: 6 Calm Lands, 9 Stolen Fayth Cavern, 12 Kilika). Area 13: 6 of 10 at ten (one
        /// unknown); area 2: all three at ten; area 6: 1 of 2; area 9: 0 of 1; area 12: 0 of 1.
        /// </summary>
        private void ArenaByRegion(bool named)
        {
            _state.ArenaKnown = true;
            int row = 0;
            void Add(int area, int captures) { _state.ArenaAreas[row] = area; _state.ArenaCaptures[row] = captures; row++; }
            for (int i = 0; i < 10; i++) Add(13, i < 6 ? 10 : (i == 9 ? 0 : 4));
            for (int i = 0; i < 3; i++) Add(2, 10);
            Add(6, 10); Add(6, 7);
            Add(9, 2);
            Add(12, 3);
            if (named)
            {
                _state.ArenaAreaNames[2] = "Besaid";
                _state.ArenaAreaNames[6] = "Calm Lands";
                _state.ArenaAreaNames[9] = "Stolen Fayth Cavern";
                _state.ArenaAreaNames[12] = "Kilika";
                _state.ArenaAreaNames[13] = "Inside Sin";
            }
        }

        [Test]
        public void CompletionistSinWithAnUnfinishedCaptureAreaListsIt()
        {
            ArenaByRegion(named: true);
            var host = LoadCompletionist(out var mod, out var svc);
            svc.NavActive = true;
            svc.SetNav(0, 24, 16, 255); // Sin
            EnterNavMap(host);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Sin"));
            var lines = CardLines(mod.OpenWindows[0]);
            Assert.That(lines, Does.Contain("· Monster Arena: Inside Sin captures, 6/10 fiends at ten"),
                "Sin's capture area is unfinished: the card says so (the old card said nothing is left)");
            Assert.That(lines, Does.Not.Contain("Nothing left in this region."), "never while an area is unfinished");

            // the Calm Lands: its own area and the Cavern's, beside the overall arena rows it keeps
            svc.SetNav(20, 24, 13, 223);
            host.Fire(ModEvent.Update);
            lines = CardLines(mod.OpenWindows[0]);
            Assert.That(lines, Does.Contain("· Monster Arena: Calm Lands captures, 1/2 fiends at ten"));
            Assert.That(lines, Does.Contain("· Monster Arena: Stolen Fayth Cavern captures, 0/1 fiends at ten"),
                "the Cavern is reached from the Calm Lands row");
            Assert.That(string.Join("\n", lines), Does.Contain("Monster Arena: Every fiend at ten"),
                "the Calm Lands keeps the overall arena rows");
            Assert.That(string.Join("\n", lines), Does.Not.Contain("Kilika captures"),
                "area 12 is Kilika (the game's own name), not the Cavern: it is not a Calm Lands row");

            // Kilika Port: area 12's captures (the keeper grid's id the game names "Kilika")
            svc.SetNav(6, 24, 3, 98);
            host.Fire(ModEvent.Update);
            Assert.That(CardLines(mod.OpenWindows[0]), Does.Contain("· Monster Arena: Kilika captures, 0/1 fiends at ten"),
                "Kilika's own capture area is listed on the Kilika Port row");

            // Besaid: every fiend at ten, so no arena row; the region's own members decide the rest
            svc.SetNav(2, 24, 2, 17);
            host.Fire(ModEvent.Update);
            Assert.That(string.Join("\n", CardLines(mod.OpenWindows[0])), Does.Not.Contain("Besaid captures"),
                "a finished area is not listed");
        }

        [Test]
        public void CompletionistArenaRowsNameUnreadAreasAndWaitForTheList()
        {
            ArenaByRegion(named: false);
            var host = LoadCompletionist(out var mod, out var svc);
            svc.NavActive = true;
            svc.SetNav(0, 24, 16, 255);
            EnterNavMap(host);
            Assert.That(CardLines(mod.OpenWindows[0]), Does.Contain("· Monster Arena: Area 13 captures, 6/10 fiends at ten"),
                "an area the game names nowhere yet reads 'Area N', as Arena Helper says it");

            // an unread arena list adds nothing: Sin then has nothing left (a guessed count would be wrong)
            _state.ArenaKnown = false;
            svc.SetNav(19, 24, 18, 208);
            host.Fire(ModEvent.Update);
            svc.SetNav(0, 24, 16, 255);
            host.Fire(ModEvent.Update);
            Assert.That(CardLines(mod.OpenWindows[0]), Does.Contain("Nothing left in this region."));
        }

        [Test]
        public void CompletionistAreaTableCoversEveryAreaConquestAreaOnce()
        {
            // the mod's AREA_REGION names a region key for each of 2..14, every key one the API gives members
            string lua = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "mods", "completionist", "main.lua"));
            var block = Regex.Match(lua, @"local AREA_REGION = \{(?<b>[^}]*)\}");
            Assert.That(block.Success, Is.True);
            var keys = new System.Collections.Generic.Dictionary<int, string>();
            foreach (Match m in Regex.Matches(block.Groups["b"].Value, @"\[(\d+)\]\s*=\s*""([a-z_]+)"""))
                keys.Add(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value);
            Assert.That(keys.Keys, Is.EquivalentTo(new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14 }));
            string api = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Modding", "ModHost.Api49.cs"));
            foreach (var kv in keys)
                Assert.That(api, Does.Contain("\"" + kv.Value + "\""), $"area {kv.Key}'s region '{kv.Value}' is one of the API's");
            Assert.That(keys[13], Is.EqualTo("sin"), "B537's census: 13 is Inside Sin");
            Assert.That(keys[14], Is.EqualTo("omega"), "14 is the Omega Ruins");
            Assert.That(keys[11], Is.EqualTo("gagazet"), "11 is Mt. Gagazet");
            string toml = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "mods", "completionist", "mod.toml"));
            Assert.That(toml, Does.Match(@"(?m)^api = 5[2-9]$"), "area_completion is API 52");
        }

        private static float LuaNumber(string lua, string name)
        {
            var m = Regex.Match(lua, @"(?m)^local\s+" + name + @"\s*=\s*(-?[0-9.]+)");
            Assert.That(m.Success, Is.True, name + " is a plain number in main.lua");
            return float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        private static string B572Between(string src, string from, string to)
        {
            int a = src.IndexOf(from, StringComparison.Ordinal);
            Assert.That(a, Is.GreaterThanOrEqualTo(0), "found: " + from);
            int b = src.IndexOf(to, a + from.Length, StringComparison.Ordinal);
            Assert.That(b, Is.GreaterThan(a), "found after it: " + to);
            return src.Substring(a, b - a);
        }
    }
}
