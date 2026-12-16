// FFXU (lane B477, jecht-sphere-count; lane B485, jecht-sphere-ten): the bundled Jecht Spheres mod counts ten
// spheres, the nine the rooms place and the tenth the story gives: a checklist of all ten (found or not, by area, in
// the order the story reaches them) in its Settings › Mods card and in the window its Esc › Mods action opens over the
// Esc menu, a toast "Jecht Sphere n/10" when one is taken, and a small count window in the field that is OFF until the
// player turns it on. The count is read on a room load, on the watch while a room shows a sphere still to take, and on
// a setting change: nothing runs on the updates in between, and the checklist is drawn from the last read.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const int PlainRoom = 7, SphereRoom = 235, MemoryScene = 333;

        private const string Counter = "counter", Checklist = "spheres", ListWindow = "jecht-list";
        private static readonly string[] Areas =
        {
            "Besaid", "S.S. Liki", "Luca", "Mi'ihen Highroad", "Mushroom Rock Road", "Moonflow", "Thunder Plains",
            "Macalania Woods - South", "Macalania Woods - Spring", "Mt. Gagazet",
        };

        private ModHost LoadJechtSpheres(out ModHost.Mod mod, out Api37Services svc, int map = PlainRoom)
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "jecht-spheres"))) Assert.Ignore("StreamingAssets/mods/jecht-spheres not present");
            svc = new Api37Services();
            _services = svc;
            _state.Map = map;
            var host = new ModHost(svc, _state, id => id == "jecht-spheres" ? true : (bool?)false, () => 0);
            host.LoadAll(_dir, bundledRoot);
            mod = host.Find("jecht-spheres");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        private void Enter(ModHost host, int map, string name)
        {
            _state.Map = map;
            host.Fire(ModEvent.MapLoaded, map, name);
        }

        private static List<string> Toasts(Services services, string id)
        {
            var list = new List<string>();
            string prefix = "toast " + id + ": ";
            foreach (var c in services.Calls) if (c.StartsWith(prefix, StringComparison.Ordinal)) list.Add(c.Substring(prefix.Length));
            return list;
        }

        private static string CountLine(ModHost.Mod mod)
        {
            foreach (var a in mod.Actions) if (a.Id == "count") return a.Label;
            return "";
        }

        private static bool[] Found(ModsPage.ModSettingList list)
        {
            var found = new bool[list.Rows.Length];
            for (int i = 0; i < found.Length; i++) found[i] = list.Rows[i].Found;
            return found;
        }

        private static string[] Texts(ModsPage.ModSettingList list)
        {
            var texts = new string[list.Rows.Length];
            for (int i = 0; i < texts.Length; i++) texts[i] = list.Rows[i].Text;
            return texts;
        }

        private static ModWindow? ChecklistWindow(ModHost.Mod mod)
        {
            foreach (var w in mod.OpenWindows) if (w.Id == ListWindow) return w;
            return null;
        }

        [Test]
        public void JechtSphereCountIsOffUntilThePlayerTurnsItOn()
        {
            var host = LoadJechtSpheres(out var mod, out var svc);
            Assert.That(host.GetModSettingIndex("jecht-spheres", Counter), Is.EqualTo(0), "off by default");
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Is.Empty, "no count window until the player asks for it");
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 2/10 found"), "the Esc › Mods line is there from the start");
            Assert.That(svc.ProgressReads, Is.EqualTo(1));
            Assert.That(svc.Asked, Is.EqualTo(new[] { PlainRoom }));
            Assert.That(mod.HandlerCount, Is.EqualTo(1), "map_loaded only");

            // nothing runs on the updates of a room without a sphere
            Updates(host, 64);
            Assert.That(svc.ProgressReads, Is.EqualTo(1), "no read on an update");
            Assert.That(svc.Asked.Count, Is.EqualTo(1));

            Assert.That(host.SetModSettingValue("jecht-spheres", Counter, true), Is.True);
            Assert.That(host.GetModSettingIndex("jecht-spheres", Counter), Is.EqualTo(1));
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "On: the window is back, folded");
            var w = mod.OpenWindows[0];
            Assert.That(w.Id, Is.EqualTo("jecht-count"));
            Assert.That(w.Title, Is.EqualTo("Jecht Spheres: 2/10"), "of ten");
            Assert.That(w.Collapsible, Is.True);
            Assert.That(w.Collapsed, Is.True, "folded to its title until the player opens it");
            Assert.That(w.Show, Is.EqualTo(ModShow.Field));
            Assert.That(w.Anchor, Is.EqualTo(ModAnchor.BottomLeft));
            Assert.That(w.Items[0].Kind, Is.EqualTo(ModItemKind.Bar));
            Assert.That(w.Items[1].Text, Does.Not.Contain("Winno"), "the S.S. Winno's scene is neither counted nor talked of");
            Assert.That(w.Items[1].Text, Does.Contain("Macalania Woods's sphere comes with the story"));

            // the player unfolds it by its title; the fold holds through the next count
            host.ToggleFold(w);
            Assert.That(w.Collapsed, Is.False);
            svc.TakenCount = 4;
            Enter(host, PlainRoom, "Besaid");
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Jecht Spheres: 4/10"));
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 4/10 found"));
            Assert.That(mod.OpenWindows[0].Collapsed, Is.False, "the player's click holds");

            Assert.That(host.SetModSettingValue("jecht-spheres", Counter, false), Is.True);
            Assert.That(mod.OpenWindows, Is.Empty, "Off: the window goes");
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 4/10 found"), "the Esc › Mods line stays");
            host.UnloadAll();
        }

        [Test]
        public void JechtSphereCountToastsASphereTakenInItsRoom()
        {
            var host = LoadJechtSpheres(out var mod, out var svc, SphereRoom);
            host.Fire(ModEvent.Update);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty, "the first read never toasts");
            Assert.That(host.Markers.Find("jecht-spheres", "sphere-2").Marker.Label, Is.EqualTo("Jecht Sphere 2/10"));
            Updates(host, 15);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty);

            // the sphere is taken in this room: the watch's 16th update reads the count
            svc.Taken = true;
            svc.Shown = false;
            svc.TakenCount = 3;
            host.Fire(ModEvent.Update);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.EqualTo(new[] { "Jecht Sphere 3/10" }));
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 3/10 found"));
            Assert.That(host.Markers.Find("jecht-spheres", "sphere-2").Marker.Label, Is.EqualTo("Jecht Sphere 3/10"));

            Updates(host, 64);
            Assert.That(Toasts(svc, "jecht-spheres"), Has.Count.EqualTo(1), "once: nothing is left to watch");
            host.UnloadAll();
        }

        [Test]
        public void JechtSphereCountToastsASphereWhoseSceneLeavesTheRoom()
        {
            // the pickup sets the bit and changes into the sphere's memory scene, another room: the count is one more
            // when that room loads, and the room we were in showed the sphere still to take
            var host = LoadJechtSpheres(out var mod, out var svc, SphereRoom);
            host.Fire(ModEvent.Update);
            svc.Taken = true;
            svc.Shown = false;
            svc.TakenCount = 3;
            Enter(host, MemoryScene, "Memory scene");
            Assert.That(Toasts(svc, "jecht-spheres"), Is.EqualTo(new[] { "Jecht Sphere 3/10" }));
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 3/10 found"));

            Enter(host, SphereRoom, "Moonflow - South Wharf");
            Assert.That(Toasts(svc, "jecht-spheres"), Has.Count.EqualTo(1), "back in the room: not again");
            Assert.That(mod.HandlerCount, Is.EqualTo(1), "the taken sphere leaves nothing to watch");
            host.UnloadAll();
        }

        [Test]
        public void JechtSphereCountToastsOnlyASphereJustTaken()
        {
            var host = LoadJechtSpheres(out var mod, out var svc);
            host.Fire(ModEvent.Update);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty);

            // a room that never showed a sphere: one more is another save, not a sphere taken here
            svc.TakenCount = 3;
            Enter(host, PlainRoom, "Besaid");
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty);
            svc.TakenCount = 7;
            Enter(host, PlainRoom, "Besaid");
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty, "a save with more spheres is not a sphere taken");
            svc.TakenCount = 1;
            Enter(host, PlainRoom, "Besaid");
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty, "fewer is not either");
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 1/10 found"), "but the line follows every read");

            // a sphere room whose sphere the save already holds: nothing was to take here
            svc.Taken = true;
            svc.Shown = false;
            svc.TakenCount = 4;
            Enter(host, SphereRoom, "Moonflow - South Wharf");
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty);
            svc.TakenCount = 5;
            Enter(host, PlainRoom, "Besaid");
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty);
            host.UnloadAll();

            // the first read after the mod loads or reloads never toasts, whatever the count is
            host = LoadJechtSpheres(out mod, out svc, SphereRoom);
            svc.TakenCount = 10;
            host.Fire(ModEvent.Update);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty);
            host.UnloadAll();
        }

        [Test]
        public void JechtSphereChecklistNamesTheTenByArea()
        {
            var host = LoadJechtSpheres(out var mod, out var svc);
            svc.Mask = 0x5; // the stub's save: Besaid and Moonflow's placed spheres (bits 0 and 2), the story's not yet
            host.Fire(ModEvent.Update);
            var list = host.ReadModSettingList("jecht-spheres", Checklist);
            Assert.That(list.Rows.Length, Is.EqualTo(10), "one row a sphere, all ten");
            Assert.That(Texts(list), Is.EqualTo(Areas), "by area, in the order the story reaches them");
            Assert.That(Found(list), Is.EqualTo(new[] { true, false, false, false, false, true, false, false, false, false }));
            Assert.That(list.Summary, Is.EqualTo("2 / 10"));
            Assert.That(list.Note, Is.EqualTo(""));
            Assert.That(svc.ProgressReads, Is.EqualTo(1), "the checklist is drawn from the last read: it reads nothing");

            // the story's sphere counts with the placed ones once the story gave it
            svc.Tenth = 1;
            svc.TakenCount = 3;
            Enter(host, PlainRoom, "Besaid");
            list = host.ReadModSettingList("jecht-spheres", Checklist);
            Assert.That(Found(list), Is.EqualTo(new[] { true, false, false, false, false, true, false, false, true, false }));
            Assert.That(list.Summary, Is.EqualTo("3 / 10"));
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 3/10 found"));

            // all ten
            svc.Mask = 0x1ff;
            svc.TakenCount = 10;
            Enter(host, PlainRoom, "Besaid");
            list = host.ReadModSettingList("jecht-spheres", Checklist);
            Assert.That(Array.TrueForAll(list.Rows, r => r.Found), Is.True, "every sphere found");
            Assert.That(list.Summary, Is.EqualTo("10 / 10"));
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 10/10 found"));

            // Macalania Woods' placed sphere is bit 7 alone, beside the story's
            svc.Mask = 0x80;
            svc.TakenCount = 2;
            Enter(host, PlainRoom, "Besaid");
            list = host.ReadModSettingList("jecht-spheres", Checklist);
            Assert.That(Found(list), Is.EqualTo(new[] { false, false, false, false, false, false, false, true, true, false }));
            Assert.That(list.Summary, Is.EqualTo("2 / 10"));
            host.UnloadAll();
        }

        [Test]
        public void JechtSphereActionOpensTheChecklistOverTheEscMenu()
        {
            var host = LoadJechtSpheres(out var mod, out var svc);
            host.Fire(ModEvent.Update);
            Assert.That(ChecklistWindow(mod), Is.Null, "nothing before the action");
            Assert.That(host.RunAction("jecht-spheres", "count"), Is.Null);
            var list = ChecklistWindow(mod);
            Assert.That(list, Is.Not.Null, "the action opens the checklist");
            Assert.That(list!.Show, Is.EqualTo(ModShow.PcMenu), "over the Esc menu");
            Assert.That(list.Closable, Is.True, "its [x] closes it");
            Assert.That(list.Title, Is.EqualTo("Jecht Spheres: 2/10"));
            Assert.That(list.Items[0].Kind, Is.EqualTo(ModItemKind.Bar));
            Assert.That(list.Items[1].Kind, Is.EqualTo(ModItemKind.Table), "the list itself");
            Assert.That(list.Items[2].Text, Does.Contain("Macalania Woods's sphere comes with the story"));
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty, "the window says it; no toast is needed");
            Assert.That(svc.ProgressReads, Is.EqualTo(2), "the action reads the count again");

            // a second confirm closes it, a third opens it again
            Assert.That(host.RunAction("jecht-spheres", "count"), Is.Null);
            Assert.That(ChecklistWindow(mod), Is.Null);
            Assert.That(host.RunAction("jecht-spheres", "count"), Is.Null);
            Assert.That(ChecklistWindow(mod), Is.Not.Null);

            // a new count reaches the open checklist
            svc.TakenCount = 5;
            Enter(host, PlainRoom, "Besaid");
            Assert.That(ChecklistWindow(mod)!.Title, Is.EqualTo("Jecht Spheres: 5/10"));
            host.UnloadAll();
            Assert.That(ChecklistWindow(mod), Is.Null, "a stopped mod's window goes with it");
        }

        [Test]
        public void JechtSphereChecklistSaysSoWithoutAGame()
        {
            var host = LoadJechtSpheres(out var mod, out var svc);
            svc.ProgressAnswer = 0;
            host.Fire(ModEvent.Update);
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: not counted yet"));
            var list = host.ReadModSettingList("jecht-spheres", Checklist);
            Assert.That(list.Rows, Is.Empty, "no list of ten unfound spheres");
            Assert.That(list.Summary, Is.EqualTo(""));
            Assert.That(list.Note, Does.Contain("No game is running"), "the card says so instead");

            Assert.That(host.RunAction("jecht-spheres", "count"), Is.Null);
            var w = ChecklistWindow(mod);
            Assert.That(w, Is.Not.Null, "the action still opens the window");
            Assert.That(w!.Title, Is.EqualTo("Jecht Spheres: not counted yet"));
            Assert.That(w.Items.Count, Is.EqualTo(1), "one line saying so, not an empty list");
            Assert.That(w.Items[0].Text, Does.Contain("No game is running"));
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty);
            Assert.That(host.SetModSettingValue("jecht-spheres", Counter, true), Is.True);
            Assert.That(mod.OpenWindows.Any(x => x.Id == "jecht-count"), Is.False, "no count, no count window");
            host.UnloadAll();
        }

        [Test]
        public void JechtSphereCounterKeepsOnlyThePlayersOwnChoice()
        {
            string bundled = Path.Combine(Application.streamingAssetsPath, "mods");
            string settings = Path.Combine(Path.GetTempPath(), "ffxu-b485-" + Guid.NewGuid().ToString("N"));
            try
            {
                var svc = new Api37Services { TakenCount = 7 };
                _services = svc;
                _state.Map = PlainRoom;

                // no saved choice: off
                var host = new ModHost(svc, _state, id => id == "jecht-spheres" ? true : (bool?)false, () => 0) { SettingsFolder = settings };
                host.LoadAll(_dir, bundled);
                host.Fire(ModEvent.Update);
                Assert.That(host.GetModSettingIndex("jecht-spheres", Counter), Is.EqualTo(0));

                // the player changes another row only: the counter was never theirs, and is not written
                Assert.That(host.SetModSettingValue("jecht-spheres", "collected", "hide"), Is.True);
                string saved = File.ReadAllText(Path.Combine(settings, "jecht-spheres.toml"));
                Assert.That(saved, Does.Contain("collected = \"hide\""));
                Assert.That(saved, Does.Not.Contain("counter"), "a row the player never set keeps the mod's default");
                host.UnloadAll();

                // a file from 1.1.0, which wrote every row with the count window then on by default: still off
                File.WriteAllText(Path.Combine(settings, "jecht-spheres.toml"), "collected = \"dim\"\ncount_window = true\n");
                host = new ModHost(svc, _state, id => id == "jecht-spheres" ? true : (bool?)false, () => 0) { SettingsFolder = settings };
                host.LoadAll(_dir, bundled);
                Assert.That(host.GetModSettingIndex("jecht-spheres", Counter), Is.EqualTo(0), "the row's key is new: it starts from its default");

                // turned on by the player: kept through the next start
                Assert.That(host.SetModSettingValue("jecht-spheres", Counter, true), Is.True);
                host.UnloadAll();
                host = new ModHost(svc, _state, id => id == "jecht-spheres" ? true : (bool?)false, () => 0) { SettingsFolder = settings };
                host.LoadAll(_dir, bundled);
                Assert.That(host.GetModSettingIndex("jecht-spheres", Counter), Is.EqualTo(1), "the player's choice is kept");
                Assert.That(host.GetModSettingIndex("jecht-spheres", "collected"), Is.EqualTo(0), "dim: as the file says");
                host.UnloadAll();
            }
            finally
            {
                if (Directory.Exists(settings)) Directory.Delete(settings, true);
            }
        }

        // The count window's [x] turns the Count window setting off (API 41's close_setting), as Settings › Mods does: the
        // card shows Off, the choice is saved, and the window stays away (a new count, another room, the next start) until
        // the player turns the setting on again. The click is a real one, on the view's [x] of the folded window.
        [Test]
        public void JechtSphereCountWindowsCrossTurnsTheSettingOff()
        {
            string bundled = Path.Combine(Application.streamingAssetsPath, "mods");
            string settings = Path.Combine(Path.GetTempPath(), "ffxu-b485-" + Guid.NewGuid().ToString("N"));
            try
            {
                var svc = new Api37Services();
                _services = svc;
                _state.Map = PlainRoom;
                var host = new ModHost(svc, _state, id => id == "jecht-spheres" ? true : (bool?)false, () => 0) { SettingsFolder = settings };
                host.LoadAll(_dir, bundled);
                var mod = host.Find("jecht-spheres");
                Assert.That(mod.Running, Is.True, mod.Error);
                host.Fire(ModEvent.Update);
                Assert.That(host.SetModSettingValue("jecht-spheres", Counter, true), Is.True);
                ModWindow w = mod.OpenWindows[0];
                Assert.That(w.Closable, Is.True, "the count window has an [x]");
                Assert.That(w.CloseSetting, Is.EqualTo(Counter), "it turns the Count window setting off");
                using (var panel = new ToastPanel())
                {
                    var views = new ModWindows(host);
                    views.AttachForTest(panel.Root);
                    var snap = new Snapshot();
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                    var cross = views.RootOfForTest(w)?.Q<Button>("mod-window-close");
                    Assert.That(cross, Is.Not.Null, "the folded window shows its [x]");
                    using (var click = ClickEvent.GetPooled()) { click.target = cross; cross.SendEvent(click); }
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                }
                Assert.That(mod.OpenWindows, Is.Empty, "closed by the player");
                Assert.That(host.FormatModSetting("jecht-spheres", Counter), Is.EqualTo("Off"), "the setting the card shows");
                Assert.That(File.ReadAllText(Path.Combine(settings, "jecht-spheres.toml")), Does.Contain("counter = false"), "saved");
                Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 2/10 found"), "the Esc › Mods line stays");

                // it stays away: another count, another room and an update bring nothing back
                svc.TakenCount = 5;
                Enter(host, PlainRoom, "Besaid");
                host.Fire(ModEvent.Update);
                Assert.That(mod.OpenWindows, Is.Empty);
                host.UnloadAll();

                // the next start finds it off
                host = new ModHost(svc, _state, id => id == "jecht-spheres" ? true : (bool?)false, () => 0) { SettingsFolder = settings };
                host.LoadAll(_dir, bundled);
                mod = host.Find("jecht-spheres");
                host.Fire(ModEvent.Update);
                Assert.That(mod.OpenWindows, Is.Empty, "still off after a restart");

                // Settings › Mods turns it on again: the window is back, folded, with its [x]
                Assert.That(host.SetModSettingValue("jecht-spheres", Counter, true), Is.True);
                Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
                Assert.That(mod.OpenWindows[0].Collapsed, Is.True);
                Assert.That(mod.OpenWindows[0].CloseSetting, Is.EqualTo(Counter));
                host.UnloadAll();
            }
            finally
            {
                if (Directory.Exists(settings)) Directory.Delete(settings, true);
            }
        }
    }
}
