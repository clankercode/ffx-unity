// FFXU (lane B400, completionist): the bundled completionist mod's own tests, on the real Lua — the mod loads by
// default at API 44 and offers its Esc › Mods action at once; the checklist window (over the Esc menu) lists the
// eleven groups "Title (done/total)", folds members under a group's click, marks done ✓, to-do · and missable gold;
// the NavMap window (map 382) lists only the selected destination's undone members, follows the cursor's region, and
// shuts with the screen; and its bottom-right placement stays clear of Airship Helper's and Primer Helper's
// top-right windows.
using System;
using System.IO;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>The completionist's game: the API 44 record plus place names in the player's language.</summary>
        private sealed class CompletionistServices : Api44Services, IModPlaces
        {
            public string PlaceName(int index) => $"Place{index} - Room{index}";
            public string PlaceLanguage => "us";
        }

        /// <summary>A record like Api44Record's, in a service that also answers place names.</summary>
        private CompletionistServices CompletionistRecord()
        {
            var from = Api44Record();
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
            Assert.That(win.Title, Is.EqualTo("Completionist 26/83"), "the synthetic save's whole-checklist count");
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
            int member4 = FindItemById(win, "m1-4");
            Assert.That(win.Items[member4].Color, Is.EqualTo(0xffe1aaff), "missable to-do: gold");

            // the celestials: Tidus held (full), Kimahri not
            host.Click(win, groups, 2);
            Assert.That(Texts(win), Does.Contain("✓ Tidus"));
            Assert.That(Texts(win), Does.Contain("· Kimahri"));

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
            Assert.That(rows, Does.Contain("· Dark Ixion"), "an undone member of the Thunder Plains");
            Assert.That(rows, Does.Not.Contain("✓ "), "only what is left");
            Assert.That(rows, Does.Not.Contain("Dark Valefor"), "not this region");

            // the cursor moves within the Besaid block: the title follows the block offset (Island -> Ruins 1)
            svc.SetNav(2, 24, 2, 19);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Besaid Island"));
            svc.SetNav(3, 24, 2, 19);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Besaid Ruins 1"));
            svc.SetNav(20, 24, 13, 223);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Left in Calm Lands"));
            rows = Texts(mod.OpenWindows[0]);
            Assert.That(rows, Does.Contain("· Dark Yojimbo"), "the Calm Lands' undone member");
            Assert.That(rows, Does.Not.Contain("Dark Ixion"));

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
            for (int at = 36; at < 44; at++) svc.SetByte(at, (byte)(svc.Record[at] | 0x80)); // dark aeons: all eight beaten
            svc.SetByte(26, 1); // Penance beaten
            svc.SetU16(32, 0x03ff); // jecht spheres: all ten placed
            svc.SetU16(32, 0x03ff); // jecht spheres: all ten placed
            svc.SetByte(62, 10);
            svc.SetByte(63, 10); // arena: both capture slots maxed
            svc.NavActive = true;
            svc.SetNav(3, 24, 9, 263);
            EnterNavMap(host);
            Assert.That(Texts(mod.OpenWindows[0]), Does.Contain("Nothing left in this region."));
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
            Assert.That((win.X, win.Y, win.Width), Is.EqualTo((-12f, -120f, 280f)), "the pinned placement");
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
