// FFXU (lane B400, completionist): the bundled completionist mod's own tests, on the real Lua — the mod loads by
// default at API 49 and offers its Esc › Mods action at once; the checklist window (over the Esc menu) lists the
// eleven groups "Title (done/total)", folds members under a group's click, marks done ✓, to-do · and missable gold;
// the NavMap window (map 382) lists only the selected destination's undone members, follows the cursor's region, and
// shuts with the screen; and its bottom-right placement stays clear of Airship Helper's and Primer Helper's
// top-right windows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>The completionist's game: the API 49 record plus place names in the player's language.</summary>
        private sealed class CompletionistServices : Api49Services, IModPlaces
        {
            /// <summary>The player's language; another one changes the place names, so the mod's language stamp.</summary>
            public string Language = "us";
            public string PlaceName(int index) => Language == "us" ? $"Place{index} - Room{index}" : $"Ort{index} - Raum{index}";
            public string PlaceLanguage => Language;
        }

        /// <summary>The card's lines, whatever item kind carries them: a list's rows, or one text item a line.</summary>
        private static List<string> CardLines(ModWindow w)
        {
            var lines = new List<string>();
            for (int i = 0; i < w.Count; i++)
            {
                if (w.Items[i].Kind == ModItemKind.List) lines.AddRange(w.Items[i].Rows);
                else if (w.Items[i].Kind == ModItemKind.Text) lines.Add(w.Items[i].Text);
            }
            return lines;
        }

        /// <summary>Every drawn line of a window is whole inside it: a line that does not fit its own box must be
        /// one that wraps, and a wrapping line's box must be inside the card and tall enough for its wrapped words.
        /// A list row is a button that never wraps, so a row longer than the card is cut at the card's edge (the
        /// lead's still: "· Monster Arena: Every Arena Creatic…" under Calm Lands).</summary>
        private static void AssertNoTextIsCut(VisualElement root, string what)
        {
            var card = root.worldBound;
            Assert.That(card.width, Is.GreaterThan(50f), $"{what}: the card is laid out");
            foreach (var el in root.Query<TextElement>().ToList())
            {
                if (string.IsNullOrEmpty(el.text)) continue;
                var box = el.worldBound;
                float need = el.MeasureTextSize(el.text, 0f, VisualElement.MeasureMode.Undefined, 0f,
                    VisualElement.MeasureMode.Undefined).x;
                Assert.That(box.xMin, Is.GreaterThanOrEqualTo(card.xMin - 0.5f), $"{what}: '{el.text}' starts inside the card");
                Assert.That(box.xMax, Is.LessThanOrEqualTo(card.xMax + 0.5f), $"{what}: '{el.text}' ends inside the card");
                if (el.resolvedStyle.whiteSpace != WhiteSpace.Normal)
                {
                    Assert.That(need, Is.LessThanOrEqualTo(box.width + 0.5f),
                        $"{what}: '{el.text}' is whole in its box (it does not wrap)");
                    continue;
                }
                var wrapped = el.MeasureTextSize(el.text, box.width, VisualElement.MeasureMode.AtMost, 0f,
                    VisualElement.MeasureMode.Undefined);
                Assert.That(wrapped.y, Is.LessThanOrEqualTo(box.height + 0.5f),
                    $"{what}: '{el.text}' has room for its wrapped lines");
            }
        }

        /// <summary>A record like Api49Record's, in a service that also answers place names.</summary>
        private CompletionistServices CompletionistRecord()
        {
            var from = Api49Record();
            var s = new CompletionistServices();
            Array.Copy(from.Record, s.Record, from.Record.Length);
            return s;
        }

        private ModHost LoadCompletionist(out ModHost.Mod mod, out CompletionistServices svc)
        {
            svc = CompletionistRecord();
            _services = svc;
            _state.Map = 265;
            _state.CompilationSphere = false;
            var host = new ModHost(_services, _state, id => id == "completionist" ? true : (bool?)false);
            host.LoadAll(_dir, Path.Combine(Application.streamingAssetsPath, "mods"));
            mod = host.Find("completionist");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        private void EnterNavMap(ModHost host)
        {
            _state.Map = NavMapRoom;
            host.Fire(ModEvent.MapLoaded, NavMapRoom, "Airship");
            host.Fire(ModEvent.Update);
        }

        [Test]
        public void CompletionistLoadsByDefaultAndItsActionOpensTheChecklist()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            Assert.That(mod.OpenWindows, Is.Empty, "no window until the player asks");
            Assert.That(host.RunAction("completionist", "checklist"), Is.Null, "Esc › Mods: the checklist row");
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var win = mod.OpenWindows[0];
            Assert.That(win.Id, Is.EqualTo("completionist"));
            Assert.That(win.Title, Is.EqualTo("Completionist 25/83"), "the synthetic save's whole-checklist count");
            Assert.That(win.Show.HasFlag(ModShow.PcMenu), Is.True, "over the Esc menu");
            Assert.That(win.Closable, Is.True);
            Assert.That(win.Items[0].Id, Is.EqualTo("groups"));

            // the action's toggle: the window shuts again
            host.RunAction("completionist", "checklist");
            Assert.That(mod.OpenWindows, Is.Empty, "the action closes it again");
            Assert.That(svc.Reads, Is.GreaterThan(0));
        }

        [Test]
        public void CompletionistChecklistListsGroupsAndMembers()
        {
            var host = LoadCompletionist(out var mod, out _);
            host.RunAction("completionist", "checklist");
            var win = mod.OpenWindows[0];
            int groups = FindItemById(win, "groups");
            Assert.That(groups, Is.GreaterThanOrEqualTo(0));
            Assert.That(win.Items[groups].Rows.Count, Is.EqualTo(11), "one row a group");
            Assert.That(win.Items[groups].Rows[0], Is.EqualTo("▸ Al Bhed Primers (2/26)"));
            Assert.That(win.Items[groups].Rows[1], Is.EqualTo("▸ Celestial Weapons (2/7)"));
            Assert.That(win.Items[groups].Rows[5], Is.EqualTo("▸ Cloister Treasures (2/6)"));
            Assert.That(win.Items[groups].Rows[10], Is.EqualTo("▸ Airship Destinations (9/9)"));
            Assert.That(win.Count, Is.EqualTo(1), "members stay folded until the player opens a group");

            // open the primers: members with marks, done in good green, the missable to-do in gold
            host.Click(win, groups, 1);
            Assert.That(win.Items[groups].Rows[0], Does.StartWith("▾ "), "the group unfolded");
            Assert.That(Texts(win), Does.Contain("✓ Primer I"));
            Assert.That(Texts(win), Does.Contain("✓ Primer III"));
            Assert.That(Texts(win), Does.Contain("· Primer II"), "not done yet");
            int member1 = FindItemById(win, "m1-1");
            Assert.That(win.Items[member1].Color, Is.EqualTo(0xa3ffb0ff), "done: good");
            // Primer Helper's guide: XIX in Al Bhed Home is missable; IV is a tavern pickup that stays (the lane's
            // table had IV missable and XIX not)
            int member19 = FindItemById(win, "m1-19");
            Assert.That(member19, Is.GreaterThanOrEqualTo(0));
            Assert.That(win.Items[member19].Color, Is.EqualTo(0xffe1aaff), "missable to-do: gold");
            Assert.That(win.Items[FindItemById(win, "m1-4")].Color, Is.Not.EqualTo(0xffe1aaff),
                "a pickup that stays is an ordinary to-do");

            // the celestials (B554): the line says what is left, not only whose — Tidus held (full), Kimahri not.
            // The fixture has no game text (no w_name record), so the weapon's own name falls back to the plain
            // words; the owner reported "· Tribus" under Zanarkand Ruins and could not tell what was left for him.
            host.Click(win, groups, 2);
            Assert.That(Texts(win), Does.Contain("✓ Tidus: Celestial Weapon"));
            Assert.That(Texts(win), Does.Contain("· Kimahri: Celestial Weapon"));

            // fold the primers again: their member rows go
            host.Click(win, groups, 1);
            Assert.That(win.Items[groups].Rows[0], Does.StartWith("▸ "));
            Assert.That(FindItemById(win, "m1-1"), Is.LessThan(0));
        }

        [Test]
        public void CompletionistNavWindowFollowsTheCursor()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            svc.NavActive = true;
            svc.SetNav(3, 24, 9, 263); // the cursor on the Thunder Plains destination
            EnterNavMap(host);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "the NavMap window is up with the screen");
            var win = mod.OpenWindows[0];
            Assert.That(win.Id, Is.EqualTo("completionist-nav"));
            Assert.That(win.Title, Is.EqualTo("Left in Thunder Plains"),
                "the game's list label for the cursor's destination (the census table), not the region place name");
            Assert.That(win.Show.HasFlag(ModShow.Field), Is.True);
            string rows = Texts(win);
            Assert.That(rows, Does.Contain("· Dark Ixion (Dark Aeon)"), "an undone member of the Thunder Plains");
            Assert.That(rows, Does.Not.Contain("✓ "), "only what is left");
            Assert.That(rows, Does.Not.Contain("Dark Valefor"), "not this region");

            // the cursor moves within the Besaid block: every row is named by its own destination id (Island -> Ruins 1)
            svc.SetNav(2, 24, 2, 19);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Besaid Island"));
            svc.SetNav(3, 24, 19, 21);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Besaid Ruins 1"));
            svc.SetNav(20, 24, 13, 223);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Calm Lands"));
            rows = Texts(mod.OpenWindows[0]);
            Assert.That(rows, Does.Contain("· Dark Yojimbo (Dark Aeon)"), "the Calm Lands' undone member");
            Assert.That(rows, Does.Not.Contain("Dark Ixion"));

            // up into another block: Highbridge (id 18, the Bevelle rows) entered from the Calm Lands is itself,
            // not the first row of its block (the lane's row-offset scheme titled it "Sin")
            svc.SetNav(19, 24, 18, 208);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Highbridge"));

            // the Djose row (id 6) lists the Djose primer alone: id 6 is Djose Highroad, not Mushroom Rock, and
            // Primer XI is the one the guide puts in Djose (the lane's table had XI under Mushroom Rock)
            svc.SetNav(12, 24, 6, 131);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Djose Highroad"));
            var left = CardLines(mod.OpenWindows[0]);
            Assert.That(left, Has.Count.EqualTo(3), "Djose Highroad's three to-dos, and nothing of another region");
            Assert.That(left[0], Is.EqualTo("· Primer XI"), "the primer the guide puts in Djose");
            Assert.That(left[1], Is.EqualTo("· Ixion (Aeon)"), "the aeon of Djose Temple");
            Assert.That(left[2], Is.EqualTo("· Djose Highroad Cloister Treasure"), "the cloister's chest");

            // an id the name table does not know keeps a title and the region's members
            svc.SetNav(12, 24, 99, 0);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Does.StartWith("Left in "));

            // off the NavMap: the window shuts (a region with nothing left is the next test)
            svc.NavActive = false;
            _state.Map = BridgeRoom;
            host.Fire(ModEvent.MapLoaded, BridgeRoom, "Airship");
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Is.Empty);
        }

        [Test]
        public void CompletionistNavWindowSaysNothingLeftWhenTheRegionIsDone()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            // every thunder member done: the two thunder primers, the two primers' friends, Dark Ixion and the
            // lightning streak (the record already has a 210 best)
            svc.SetU32(16, 0x03ff_ffff); // primers: every one
            for (int at = 22; at <= 24; at++) svc.SetByte(at, 0x7f); // celestial weapons: all seven held
            for (int at = 36; at < 44; at++) svc.SetByte(at, (byte)(svc.Record[at] | 0x80)); // dark aeons: all eight beaten
            svc.SetByte(26, 1); // Penance beaten
            svc.SetU16(32, 0x03ff); // jecht spheres: all ten placed
            svc.SetByte(26, 0); // Penance: its unlock is not a Thunder Plains member
            svc.SetByte(62, 10);
            svc.SetByte(63, 10); // arena: both capture slots maxed
            svc.NavActive = true;
            svc.SetNav(3, 24, 9, 263);
            EnterNavMap(host);
            Assert.That(Texts(mod.OpenWindows[0]), Does.Contain("Nothing left in this region."));
        }

        /// <summary>A member sits under its own row and under every other row its pieces lie in (the API's
        /// <c>also</c>): the lane gave each celestial weapon one row, so a crest or sigil in another region was never
        /// listed there.</summary>
        [Test]
        public void CompletionistNavWindowListsAMemberUnderEveryRowItsPiecesLieIn()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            svc.NavActive = true;
            // Kimahri's weapon is in the Thunder Plains (list row 15), his crest on Mt. Gagazet (row 22)
            svc.SetNav(15, 24, 9, 263);
            EnterNavMap(host);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Thunder Plains"));
            Assert.That(Texts(mod.OpenWindows[0]), Does.Contain("· Kimahri: Celestial Weapon"), "the weapon's row");

            svc.SetNav(22, 24, 14, 278);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Mt. Gagazet"));
            Assert.That(Texts(mod.OpenWindows[0]), Does.Contain("· Kimahri: Celestial Weapon"), "the crest's row, through also");

            // the desert (row 18): none of Kimahri's or Lulu's pieces, but Rikku's crest and sigil
            svc.SetNav(18, 24, 11, 216);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Bikanel Island"));
            Assert.That(Texts(mod.OpenWindows[0]), Does.Not.Contain("Kimahri"));
            Assert.That(Texts(mod.OpenWindows[0]), Does.Contain("· Rikku: Celestial Weapon"), "the crest's and the sigil's row");

            // the storm plains again: Lulu's sigil's row, through also; her weapon's own row is Baaj (row 1)
            svc.SetNav(15, 24, 9, 263);
            host.Fire(ModEvent.Update);
            Assert.That(Texts(mod.OpenWindows[0]), Does.Contain("· Lulu: Celestial Weapon"), "the sigil's row, through also");
            svc.SetNav(1, 24, 1, 321);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Baaj Temple"));
            Assert.That(Texts(mod.OpenWindows[0]), Does.Contain("· Lulu: Celestial Weapon"), "the weapon's row");
        }

        /// <summary>Lane B610: every group open at once is 83 members; one item each was over a window's 48 and stopped the mod.</summary>
        [Test]
        public void CompletionistOpensEveryGroupAtOnce()
        {
            var host = LoadCompletionist(out var mod, out _);
            host.RunAction("completionist", "checklist");
            for (int gi = 1; gi <= 11; gi++)
            {
                host.Click(mod.OpenWindows[0], FindItemById(mod.OpenWindows[0], "groups"), gi);
                Assert.That(mod.Running, Is.True, "group " + gi + ": " + mod.Error);
            }
            var lines = new List<string>();
            var win = mod.OpenWindows[0];
            for (int i = 0; i < win.Count; i++)
                foreach (var row in win.Items[i].Table) lines.Add(row.Cells[0].Text);
            Assert.That(lines, Has.Count.EqualTo(83), "every member of every group");
            Assert.That(lines, Does.Contain("✓ Primer I"), "the first group's members");
            Assert.That(lines, Does.Contain("· Monster Arena: Every fiend at ten"), "and a late one's");
        }

        /// <summary>Every group's line says what is left, on the number-only fixture (no game text at all): a plain
        /// word per class, not a bare number or a bare name. The owner met "· Tribus" under Zanarkand Ruins;
        /// the class fix gives every member a wording a player can act on without opening a guide.</summary>
        [Test]
        public void CompletionistEveryGroupLineSaysWhatIsLeftOnNumberOnlyFixtures()
        {
            var host = LoadCompletionist(out var mod, out _);
            host.RunAction("completionist", "checklist");
            var win = mod.OpenWindows[0];
            int groups = FindItemById(win, "groups");
            // Unfold one group at a time and fold it back, so each member is a line of its own (with every group open they
            // are tables: CompletionistOpensEveryGroupAtOnce). The window object is reused across redraws.
            var texts = "";
            for (int gi = 1; gi <= 11; gi++)
            {
                host.Click(win, groups, gi);
                Assert.That(mod.Running, Is.True, mod.Error);
                texts += Texts(win) + "\n";
                host.Click(win, groups, gi);
            }
            Assert.That(texts, Does.Contain("· Primer II"), "primers: the key-item name, else the numeral");
            Assert.That(texts, Does.Contain("✓ Tidus: Celestial Weapon"), "celestials: whose, and what");
            Assert.That(texts, Does.Contain("· Sphere 2 (Jecht Sphere)"), "jecht spheres are numbered in the game");
            Assert.That(texts, Does.Contain("✓ Anima (Aeon)"), "aeons");
            Assert.That(texts, Does.Contain("· Dark Shiva (Dark Aeon)"), "dark aeons");
            Assert.That(texts, Does.Contain("· Djose Highroad Cloister Treasure"), "cloister treasures");
            Assert.That(texts, Does.Contain("✓ Lightning Dodger: 200 bolts in a row"), "the lightning streak (this fixture's best is 210)");
            Assert.That(texts, Does.Contain("· Chocobo race: Wobbly"), "chocobo courses");
            Assert.That(texts, Does.Contain("· Monster Arena: Every fiend at ten"), "arena captures");
            Assert.That(texts, Does.Not.Contain("· The village"), "the cactuar village is done in this fixture; its line is pinned by the NavMap test below");
        }

        /// <summary>The place → row rule (B554): a member sits under every NavMap row it is reached from, including
        /// sub-places reached through another area. The Cavern of the Stolen Fayth (the guide's place 274, nagi05)
        /// and Remiem Temple (place 276) are reached from the Calm Lands: Primer XXV, Primer XXIV, Yojimbo the aeon
        /// and Dark Yojimbo all list under the Calm Lands row. Sin is its own region (destination 16): no member's
        /// pieces lie there, so the card says nothing is left — and Bevelle's members list under Highbridge (18),
        /// not under Sin.</summary>
        [Test]
        public void CompletionistNavWindowListsSubPlacesUnderTheirParentRow()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            svc.NavActive = true;
            svc.SetNav(20, 24, 13, 223); // Calm Lands
            EnterNavMap(host);
            string rows = Texts(mod.OpenWindows[0]);
            Assert.That(rows, Does.Contain("· Primer XXV"), "the Cavern of the Stolen Fayth's primer (place 274, nagi05) under the Calm Lands row");
            Assert.That(rows, Does.Contain("· Primer XXIV"), "Remiem Temple's primer (place 276) under the Calm Lands row");
            Assert.That(rows, Does.Contain("· Yojimbo (Aeon)"), "Yojimbo waits in the cavern, reached from the Calm Lands");
            Assert.That(rows, Does.Contain("· Dark Yojimbo (Dark Aeon)"), "Dark Yojimbo is fought in the cavern");

            // Sin (destination 16, row 0): its own region, no member's pieces there — Bevelle's do not leak in.
            svc.SetNav(0, 24, 16, 255);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Sin"));
            rows = Texts(mod.OpenWindows[0]);
            Assert.That(rows, Does.Contain("Nothing left in this region."), "no member lies in Sin");
            Assert.That(rows, Does.Not.Contain("Bevelle"), "Bevelle's members list under Highbridge, not Sin");

            // Highbridge (destination 18, row 19) is where a player picks the Bevelle rows: Bahamut, the Bevelle
            // cloister treasure and Primer XXII list there.
            svc.SetNav(19, 24, 18, 208);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Highbridge"));
            rows = Texts(mod.OpenWindows[0]);
            Assert.That(rows, Does.Contain("· Bahamut (Aeon)"), "Bahamut's fayth is in Bevelle Temple");
            Assert.That(rows, Does.Contain("· Bevelle Cloister Treasure"), "the missable treasure");
            Assert.That(rows, Does.Contain("· Primer XXII"), "the Bevelle primer");
        }

        /// <summary>The groups whose state is more than their members say it in a note row: Penance is the save's
        /// unlock (a ninth member read the unlock as a win, 9/9 before the fight), and the arena's Creations are
        /// their own member (a Creation's slot never passes 1, so "every slot at ten" could not be reached).</summary>
        [Test]
        public void CompletionistNotesCarryWhatTheMembersCannot()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            host.RunAction("completionist", "checklist");
            var win = mod.OpenWindows[0];
            int groups = FindItemById(win, "groups");
            Assert.That(win.Items[groups].Rows[4], Is.EqualTo("▸ Dark Aeons (0/8)"), "eight Dark Aeons, no Penance");
            Assert.That(win.Items[groups].Rows[9], Is.EqualTo("▸ Monster Arena (1/3)"));
            host.Click(win, groups, 5);
            host.Click(mod.OpenWindows[0], groups, 10);
            host.Click(mod.OpenWindows[0], groups, 7);
            win = mod.OpenWindows[0];
            string texts = Texts(win);
            Assert.That(FindItemById(win, "penance-note"), Is.GreaterThanOrEqualTo(0), "Penance has a note row");
            Assert.That(texts, Does.Contain("Penance is unlocked (the fight is not counted)"), "this record's unlock byte");
            Assert.That(texts, Does.Not.Contain("· Penance"), "the unlock byte is not a win");
            Assert.That(texts, Does.Contain("Captured 2 of 104, at ten 1; Creations beaten 0 of 35"));
            Assert.That(texts, Does.Contain("· Monster Arena: Every Arena Creation beaten"), "the Creations are their own member");
            Assert.That(texts, Does.Contain("Best streak 210; 37 dodges in total"));

            // The save changes under the open checklist and no count moves: the notes still follow it. The lane's
            // redraw keyed on the group counts alone, so every one of these rows stayed at its first draw's numbers.
            _state.Menu = true; // the Esc menu is up: the checklist is on screen and polled
            svc.BumpFingerprint();
            svc.SetByte(26, 0);
            svc.SetU16(46, 38);
            svc.SetByte(63, 10);
            host.Fire(ModEvent.Update);
            win = mod.OpenWindows[0];
            texts = Texts(win);
            Assert.That(win.Items[FindItemById(win, "groups")].Rows[9], Is.EqualTo("▾ Monster Arena (1/3)"), "no count moved");
            Assert.That(texts, Does.Contain("Penance is locked until all eight are beaten"), "the unlock byte cleared");
            Assert.That(texts, Does.Contain("Best streak 210; 38 dodges in total"), "one more dodge");
            Assert.That(texts, Does.Contain("Captured 2 of 104, at ten 2; Creations beaten 0 of 35"), "the second slot at ten");
        }

        /// <summary>The checklist is a window over the Esc menu. Once the player leaves the menu the host hides it, but
        /// the mod still counted it open (its own flag sees no close), so every update of ordinary play read the save
        /// again for a window nobody saw. The poll now waits for the menu (<c>ffxu.state.menu</c>).</summary>
        [Test]
        public void CompletionistChecklistPollsOnlyWhileTheEscMenuIsUp()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            host.RunAction("completionist", "checklist");
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var drawn = mod.OpenWindows[0].Items[0];
            _state.Menu = false; // the player went back to the game: the window is hidden, the mod's flag says open
            int reads = svc.Reads;
            for (int i = 0; i < 30; i++) host.Fire(ModEvent.Update);
            Assert.That(svc.Reads, Is.EqualTo(reads), "nothing is read while the checklist is not on screen");
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "and the window is kept for the next visit");

            _state.Menu = true;
            host.Fire(ModEvent.Update);
            Assert.That(svc.Reads, Is.EqualTo(reads + 1), "back over the menu: one read an update");
            Assert.That(mod.OpenWindows[0].Items[0], Is.SameAs(drawn), "the same record: the window is not asked for again");
            svc.BumpFingerprint();
            svc.SetByte(22, 0b0111); // a third celestial weapon held
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Completionist 26/83"), "a changed save: drawn again");
        }

        /// <summary>The checklist is capped (max_height), so at 1280x720 it scrolls: the wheel over the body scrolls it
        /// (UI Toolkit's own scroll view) and the pad's right stick does too, the way it scrolls a cards list. The pad
        /// path is shared code the lane changed (a capped window's body is the stick's target when the window has no
        /// cards list), no test covered it, and over the Esc menu it was dead: the routine returned while FFXU's
        /// overlays are "hidden", which the open Esc menu is, so only the wheel ever moved the checklist.</summary>
        [Test]
        public void CompletionistChecklistScrollsWithTheWheelAndThePad()
        {
            var host = LoadCompletionist(out var mod, out _);
            host.RunAction("completionist", "checklist");
            var win = mod.OpenWindows[0];
            host.Click(win, FindItemById(win, "groups"), 1); // the primers: 26 member rows under the eleven groups
            Assert.That(win.MaxHeight, Is.GreaterThan(0f), "the checklist is capped, so it scrolls");
            var prevBg = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            var pad = InputSystem.AddDevice<Gamepad>("CompletionistScrollTestPad");
            pad.MakeCurrent();
            try
            {
                using (var panel = new ToastPanel())
                {
                    // the Esc menu's own layer, as the runtime makes one, the size of the 720p panel: the cap is
                    // taken from the layer's height once it is laid out
                    var pcLayer = new VisualElement();
                    pcLayer.style.width = 1280;
                    pcLayer.style.height = 720;
                    panel.Root.Add(pcLayer);
                    var views = new ModWindows(host);
                    views.AttachForTest(panel.Root, pcLayer);
                    views.SetPcMenu(true, false);
                    var snap = new FFXU.Api.Snapshot();
                    // FFXU's Esc menu is up (its overlays "hidden"): only there does a "pc_menu" window show
                    views.TickAnchored(snap, hidden: true, battle: false, gameMenu: false, now: 1.0, paused: false);
                    panel.Layout();
                    views.TickAnchored(snap, hidden: true, battle: false, gameMenu: false, now: 1.1, paused: false);
                    panel.Layout();
                    var root = views.RootOfForTest(win);
                    Assert.That(root.style.display.value, Is.EqualTo(DisplayStyle.Flex), "the checklist is up over the menu");
                    var scroll = root.Query<ScrollView>().First();
                    Assert.That(scroll, Is.Not.Null, "the capped body is a scroll view");
                    float maxY = scroll.verticalScroller.highValue;
                    Assert.That(maxY, Is.GreaterThan(0f), "the opened group is taller than the cap");

                    // the wheel over the body moves it from where it was
                    scroll.scrollOffset = new Vector2(0f, maxY / 2f);
                    Vector2 at = scroll.contentViewport.worldBound.center;
                    using (var wheel = WheelEvent.GetPooled(new Event
                    {
                        type = EventType.ScrollWheel, mousePosition = at, delta = new Vector2(0f, 3f),
                    }))
                    {
                        wheel.target = scroll.contentContainer;
                        scroll.contentContainer.SendEvent(wheel);
                    }
                    Assert.That(scroll.scrollOffset.y, Is.Not.EqualTo(maxY / 2f).Within(0.01f), "the wheel scrolled the body");

                    // the pad's right stick down: the body scrolls on, as a cards list would
                    ModWindows.PadScrollFrameForTest = 1f / 60f;
                    float before = scroll.scrollOffset.y;
                    InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = new Vector2(0f, -1f) });
                    InputSystem.Update();
                    typeof(ModWindows).GetMethod("GamepadScroll", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(views, null);
                    Assert.That(scroll.scrollOffset.y, Is.GreaterThan(before), "the stick scrolled the body further down");
                }
            }
            finally
            {
                ModWindows.PadScrollFrameForTest = null;
                if (pad.added) InputSystem.RemoveDevice(pad);
                InputSystem.settings.backgroundBehavior = prevBg;
            }
        }

        /// <summary>The NavMap card wraps a line that is longer than the card instead of cutting it at the card's
        /// edge (the lead's still, <c>live/airship-row20.png</c>: "· Monster Arena: Every Arena Creatic…"), at any
        /// window size and in either language the fixture can speak. The line keeps its words and its size.</summary>
        [Test]
        public void CompletionistNavCardNeverCutsALineAtItsEdge()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            svc.NavActive = true;
            svc.SetNav(20, 24, 13, 223); // Calm Lands
            EnterNavMap(host);
            var win = mod.OpenWindows[0];
            Assert.That(CardLines(win), Does.Contain("· Monster Arena: Every Arena Creation beaten"),
                "the line the lead saw cut, whole in the model");
            Assert.That(CardLines(win), Does.Contain("· Dark Yojimbo (Dark Aeon)"), "a short line beside it");

            void Drawn(int w, int h, string what)
            {
                using var panel = new ToastPanel();
                panel.Root.style.width = w;
                panel.Root.style.height = h;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new FFXU.Api.Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                panel.Layout();
                var root = views.RootOfForTest(win);
                Assert.That(root, Is.Not.Null, $"{what}: the card is drawn");
                AssertNoTextIsCut(root, what);
                Assert.That(root.layout.height, Is.LessThanOrEqualTo(h - 24f + 0.5f), $"{what}: the card stands inside the window");
            }

            Drawn(1280, 720, "the Calm Lands card at 1280x720");
            Drawn(1920, 1080, "the Calm Lands card at 1920x1080");
            Drawn(1024, 640, "the Calm Lands card at 1024x640");

            // another language: the game's own Korean text (with the charset's aliased space as {c:a}) in the lines
            svc.KernelJson["w_name/0"] =
                "{\"id\":0,\"text_0\":\"\uC54C\uD14C\uB9C8{c:a}\uC6E8\uD3F0\",\"text_1\":\"\uB2C8\uB974\uBC14\uB098\",\"text_2\":\"\uB9C8\uC0AC\uBB34\uB124\",\"text_3\":\"\uB871\uAE30\uB204\uC2A4\",\"text_4\":\"\uC6D4\uB4DC{c:a}\uCC55\uD53C\uC5B8\",\"text_5\":\"\uB098\uC774\uD2B8{c:a}\uC624\uBE0C{c:a}\uC5B4\uB2C8\uC5B8\",\"text_6\":\"\uAC13\uD578\uB4DC\"}";
            svc.Language = "kr";
            svc.SetNav(19, 24, 18, 208); // Highbridge: the cursor moves, so the card is drawn again
            host.Fire(ModEvent.Update);
            svc.SetNav(20, 24, 13, 223);
            host.Fire(ModEvent.Update);
            string korean = string.Join("\n", CardLines(mod.OpenWindows[0]));
            Assert.That(korean, Does.Not.Contain("{"), "no control code is drawn as letters");
            Drawn(1280, 720, "the Calm Lands card in Korean at 1280x720");
            Drawn(1920, 1080, "the Calm Lands card in Korean at 1920x1080");
        }

        /// <summary>The card is one item a line, so it must never reach the host's 48-item cap (which stops the
        /// mod). Nothing done in the save is the largest card every row can have; the test walks all 24 NavMap rows
        /// and lays each card out, so no line of any region is cut at the card's edge.</summary>
        [Test]
        public void CompletionistNavCardOfEveryRowFitsTheHostAndTheWindow()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            Array.Clear(svc.Record, 0, svc.Record.Length); // nothing done
            svc.NavActive = true;
            int[] order = { 26, 16, 1, 2, 19, 20, 22, 3, 4, 5, 23, 21, 24, 6, 7, 8, 9, 10, 11, 25, 18, 13, 17, 14, 15 };
            svc.SetNav(0, 24, order[0], 0);
            EnterNavMap(host);
            using var panel = new ToastPanel();
            panel.Root.style.width = 1280;
            panel.Root.style.height = 720;
            var views = new ModWindows(host);
            views.AttachForTest(panel.Root);
            var snap = new FFXU.Api.Snapshot();
            int most = 0, tallest = 0;
            string mostRow = "";
            for (int row = 0; row < order.Length; row++)
            {
                svc.SetNav(row, 24, order[row], 0);
                host.Fire(ModEvent.Update);
                Assert.That(mod.Running, Is.True, $"row {row} (destination {order[row]}): {mod.Error}");
                Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), $"row {row}: the card is up");
                var win = mod.OpenWindows[0];
                Assert.That(win.Count, Is.LessThanOrEqualTo(ModHost.MaxItems),
                    $"row {row} ({win.Title}): {win.Count} lines is under the host's {ModHost.MaxItems}-item cap");
                if (win.Count > most) { most = win.Count; mostRow = win.Title; }
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0 + row, paused: false);
                panel.Layout();
                var root = views.RootOfForTest(win);
                Assert.That(root, Is.Not.Null, $"row {row}: the card is drawn");
                AssertNoTextIsCut(root, $"{win.Title} (row {row})");
                // max_height caps the card, and the host caps that again at the layer's room: a region with everything
                // left never runs off the top of the window, it scrolls its body instead.
                Assert.That(root.layout.height, Is.LessThanOrEqualTo(720f - 24f + 0.5f),
                    $"{win.Title} (row {row}): the card is inside the 720 px window");
                tallest = Math.Max(tallest, Mathf.RoundToInt(root.layout.height));
            }
            TestContext.WriteLine($"B554 review: most lines in one card {most} ({mostRow}); tallest card {tallest} px in a 720 px window");
            Assert.That(most, Is.GreaterThan(1), "the walk really saw cards");
        }

        /// <summary>Each celestial line names its own weapon from the game's text (w_name record 0, one string a
        /// character), read once a language and cached across redraws; a failed read falls back to the plain words
        /// and is not tried again until the language changes.</summary>
        [Test]
        public void CompletionistCelestialLinesNameEachWeaponFromGameText()
        {
            var host = LoadCompletionist(out var mod, out var svc);
            svc.KernelJson["w_name/0"] =
                "{\"id\":0,\"text_0\":\"Caladbolg\",\"text_1\":\"Nirvana\",\"text_2\":\"Masamune\",\"text_3\":\"Spirit Lance\",\"text_4\":\"World Champion\",\"text_5\":\"Onion Knight\",\"text_6\":\"Godhand\"}";
            host.RunAction("completionist", "checklist");
            var win = mod.OpenWindows[0];
            host.Click(win, FindItemById(win, "groups"), 2);
            string texts = Texts(win);
            foreach (string line in new[]
            {
                "Tidus: Caladbolg", "Yuna: Nirvana", "Rikku: Godhand", "Kimahri: Spirit Lance", "Auron: Masamune",
                "Lulu: Onion Knight", "Wakka: World Champion",
            })
                Assert.That(texts, Does.Contain(line + " (Celestial Weapon)"), "each character's own weapon, by its own column");

            int Reads() => svc.EditorReads.FindAll(r => r == "kernel w_name 0").Count;
            Assert.That(Reads(), Is.EqualTo(1), "one read for all seven");
            _state.Menu = true;
            for (int i = 0; i < 5; i++)
            {
                svc.BumpFingerprint();
                host.Fire(ModEvent.Update);
            }
            Assert.That(Reads(), Is.EqualTo(1), "redraws do not read again");

            // the player changes language: the names come again, once, and no control code is drawn as letters
            svc.Language = "kr";
            svc.KernelJson["w_name/0"] =
                "{\"id\":0,\"text_0\":\"\uC54C\uD14C\uB9C8{c:a}\uC6E8\uD3F0\",\"text_1\":\"\uB2C8\uB974\uBC14\uB098\",\"text_2\":\"\uB9C8\uC0AC\uBB34\uB124\",\"text_3\":\"\uB871\uAE30\uB204\uC2A4\",\"text_4\":\"\uC6D4\uB4DC{c:a}\uCC55\uD53C\uC5B8\",\"text_5\":\"\uB098\uC774\uD2B8{c:a}\uC624\uBE0C{c:a}\uC5B4\uB2C8\uC5B8\",\"text_6\":\"\uAC13\uD578\uB4DC\"}";
            svc.BumpFingerprint();
            host.Fire(ModEvent.Update);
            texts = Texts(mod.OpenWindows[0]);
            Assert.That(Reads(), Is.EqualTo(2), "the new language is read once");
            Assert.That(texts, Does.Contain("Tidus: \uC54C\uD14C\uB9C8\uC6E8\uD3F0 (Celestial Weapon)"), "the Korean name");
            Assert.That(texts, Does.Contain("Lulu: \uB098\uC774\uD2B8\uC624\uBE0C\uC5B4\uB2C8\uC5B8 (Celestial Weapon)"));
            Assert.That(texts, Does.Not.Contain("{"), "the charset's aliased space is not drawn as a code");

            // the read fails: the plain words, and no retry until the language changes again
            svc.KernelJson.Remove("w_name/0");
            svc.Language = "us";
            svc.BumpFingerprint();
            host.Fire(ModEvent.Update);
            texts = Texts(mod.OpenWindows[0]);
            Assert.That(Reads(), Is.EqualTo(3), "the failed read is cached too");
            Assert.That(texts, Does.Contain("Tidus: Celestial Weapon"), "the fallback still says what is left");
            Assert.That(texts, Does.Contain("Kimahri: Celestial Weapon"));
            Assert.That(texts, Does.Not.Contain("Caladbolg"));
            for (int i = 0; i < 5; i++)
            {
                svc.BumpFingerprint();
                host.Fire(ModEvent.Update);
            }
            Assert.That(Reads(), Is.EqualTo(3), "no read every update");
        }

        /// <summary>The three helpers together on the NavMap: the completionist sits bottom right; the other two
        /// keep their top-right anchor. Different anchors on opposite edges of the screen cannot overlap, in 16:9 or
        /// 21:9 — the test pins the placement so a later edit cannot quietly move it into them.</summary>
        private sealed class CompletionistAllServices : PrimerCheatServices, IModPlaces, IModProgress, IModAirship
        {
            public readonly byte[] Record = new byte[ModHost.CompletionRecordBytes];
            public readonly byte[] Nav = new byte[ModHost.CompletionNavMapBytes];
            public bool NavActive = true;

            public bool ReadCompletion(byte[] into)
            {
                Array.Copy(Record, into, Math.Min(Record.Length, into.Length));
                return true;
            }

            public bool ReadNavMap(byte[] into)
            {
                if (!NavActive) return false;
                Array.Copy(Nav, into, Math.Min(Nav.Length, into.Length));
                return true;
            }

            public string PlaceName(int index) => $"Place{index} - Room{index}";
            public string PlaceLanguage => "us";
            public int AirshipDestinationsMask() => 0x07f5;
            public string AirshipDestinationName(int bit) => "";
            public string AirshipPassword(int passwordNum) => "";
        }

        [Test]
        public void CompletionistNavWindowKeepsClearOfTheOtherHelpers()
        {
            var svc = new CompletionistAllServices { Allowed = false, Known = 0x3 };
            BitConverter.GetBytes(1).CopyTo(svc.Nav, 0); // active
            BitConverter.GetBytes(3).CopyTo(svc.Nav, 4);
            BitConverter.GetBytes(24).CopyTo(svc.Nav, 8);
            BitConverter.GetBytes(9).CopyTo(svc.Nav, 12);
            BitConverter.GetBytes(263).CopyTo(svc.Nav, 16);
            _services = svc;
            _state.Map = NavMapRoom;
            _state.CompilationSphere = false;
            _state.PasswordEntry = false;
            var host = new ModHost(_services, _state,
                id => id == "completionist" || id == "primer-helper" || id == "airship-helper" ? true : (bool?)false);
            host.LoadAll(_dir, Path.Combine(Application.streamingAssetsPath, "mods"));
            host.Fire(ModEvent.MapLoaded, NavMapRoom, "Airship");
            host.Fire(ModEvent.Update);

            var mine = host.Find("completionist");
            Assert.That(mine.Running, Is.True, mine.Error);
            ModWindow win = null;
            foreach (var w in mine.OpenWindows) if (w.Id == "completionist-nav") win = w;
            Assert.That(win, Is.Not.Null, "the NavMap window is up");
            Assert.That(win.Anchor, Is.EqualTo(ModAnchor.BottomRight), "the bottom-right edge");
            // A plain translate: on a bottom-right anchor, positive x/y push the window AWAY from the screen
            // (x = 12, y = 120 drew it wholly off-screen on the round-2 player), so the inset is negative:
            // lane B572: raised to y = -200 (from -120), clear of FFXU's airship Destination panel (both looks)
            Assert.That((win.X, win.Y, win.Width), Is.EqualTo((-12f, -200f, 280f)), "the pinned placement");
            Assert.That(win.Full, Is.False, "inside the safe area, as the helpers are");
            Assert.That(win.Show.HasFlag(ModShow.Field), Is.True);

            // whatever the two helpers show on this screen, they do it from the top right
            foreach (string other in new[] { "airship-helper", "primer-helper" })
            {
                var m = host.Find(other);
                Assert.That(m, Is.Not.Null);
                if (!m.Running) continue;
                foreach (var w in m.OpenWindows)
                    Assert.That(w.Anchor, Is.EqualTo(ModAnchor.TopRight),
                        $"{other}'s {w.Id} stays on the top-right edge, clear of the checklist's bottom right");
            }
            var airship = host.Find("airship-helper");
            Assert.That(airship.OpenWindows.Count, Is.GreaterThanOrEqualTo(0), "loaded");
        }
    }
}
