// FFXU (lane B477, jecht-sphere-count): the bundled Jecht Spheres mod shows how many spheres are found in every room —
// a small window in the field folded to its title "Jecht Spheres: n/9", the same count in its Esc › Mods action, and a
// toast "Jecht Sphere n/9" when one is taken. The count is read on a room load, on the watch while a room shows a
// sphere still to take, and on a setting change: nothing runs on the updates in between.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const int PlainRoom = 7, SphereRoom = 235, MemoryScene = 333;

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

        [Test]
        public void JechtSphereCountShowsInEveryRoomFromOneRead()
        {
            var host = LoadJechtSpheres(out var mod, out var svc);
            Assert.That(host.GetModSettingIndex("jecht-spheres", "count_window"), Is.EqualTo(1), "the count window is on by default");
            Assert.That(mod.OpenWindows, Is.Empty, "nothing before the first update");
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: not counted yet"), "the Esc › Mods line is there from the start");

            // Besaid: no sphere here, and the count is shown all the same
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var w = mod.OpenWindows[0];
            Assert.That(w.Id, Is.EqualTo("jecht-count"));
            Assert.That(w.Title, Is.EqualTo("Jecht Spheres: 2/9"), "the count is in the title, so it shows while folded");
            Assert.That(w.Collapsible, Is.True);
            Assert.That(w.Collapsed, Is.True, "folded to its title until the player opens it");
            Assert.That(w.Show, Is.EqualTo(ModShow.Field));
            Assert.That(w.Anchor, Is.EqualTo(ModAnchor.BottomLeft));
            Assert.That(w.Count, Is.EqualTo(2));
            Assert.That(w.Items[0].Kind, Is.EqualTo(ModItemKind.Bar));
            Assert.That(w.Items[1].Text, Does.Contain("S.S. Winno"), "the body says which spheres are counted");
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 2/9 found"));
            foreach (var a in mod.Actions) if (a.Id == "count") Assert.That(a.Description, Does.Contain("S.S. Winno"));
            Assert.That(svc.ProgressReads, Is.EqualTo(1), "one read: the window and the line share it");
            Assert.That(svc.Asked, Is.EqualTo(new[] { PlainRoom }));
            Assert.That(mod.HandlerCount, Is.EqualTo(1), "map_loaded only");

            // nothing runs on the updates of a room without a sphere
            Updates(host, 64);
            Assert.That(svc.ProgressReads, Is.EqualTo(1), "no read on an update");
            Assert.That(svc.Asked.Count, Is.EqualTo(1));
            Assert.That(mod.HandlerCount, Is.EqualTo(1));

            // a room with a sphere still to take: the same count, one read for the room
            Enter(host, SphereRoom, "Moonflow - South Wharf");
            Assert.That(svc.ProgressReads, Is.EqualTo(2));
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Jecht Spheres: 2/9"));
            Assert.That(host.Markers.CountForMod("jecht-spheres"), Is.EqualTo(1), "and the room's sphere is marked as before");

            // the count can only change in a sphere's room or under a load; a room load shows the new one at once
            svc.TakenCount = 5;
            Enter(host, PlainRoom, "Besaid");
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Jecht Spheres: 5/9"));
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 5/9 found"));
            Assert.That(svc.ProgressReads, Is.EqualTo(3), "one read a room load");
            host.UnloadAll();
            Assert.That(mod.OpenWindows, Is.Empty, "a stopped mod's window goes with it");
        }

        [Test]
        public void JechtSphereCountToastsASphereTakenInItsRoom()
        {
            var host = LoadJechtSpheres(out var mod, out var svc, SphereRoom);
            host.Fire(ModEvent.Update);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty, "the first read never toasts");
            Updates(host, 15);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty);

            // the sphere is taken in this room: the watch's 16th update reads the count
            svc.Taken = true;
            svc.Shown = false;
            svc.TakenCount = 3;
            host.Fire(ModEvent.Update);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.EqualTo(new[] { "Jecht Sphere 3/9" }));
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Jecht Spheres: 3/9"));
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 3/9 found"));
            Assert.That(host.Markers.Find("jecht-spheres", "sphere-2").Marker.Label, Is.EqualTo("Jecht Sphere 3/9"));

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
            Assert.That(Toasts(svc, "jecht-spheres"), Is.EqualTo(new[] { "Jecht Sphere 3/9" }));
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Jecht Spheres: 3/9"));

            Enter(host, SphereRoom, "Moonflow - South Wharf");
            Assert.That(Toasts(svc, "jecht-spheres"), Has.Count.EqualTo(1), "back in the room: not again");
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Jecht Spheres: 3/9"));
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
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Jecht Spheres: 1/9"), "but the window follows every read");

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
            svc.TakenCount = 9;
            host.Fire(ModEvent.Update);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.Empty);
            host.UnloadAll();
        }

        [Test]
        public void JechtSphereCountSettingShowsAndHidesTheWindow()
        {
            var host = LoadJechtSpheres(out var mod, out var svc);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));

            Assert.That(host.SetModSettingValue("jecht-spheres", "count_window", false), Is.True);
            Assert.That(mod.OpenWindows, Is.Empty, "Off: the window goes");
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: 2/9 found"), "the Esc › Mods line stays");
            Assert.That(svc.ProgressReads, Is.EqualTo(2), "a setting change reads the count once");

            Assert.That(host.SetModSettingValue("jecht-spheres", "count_window", true), Is.True);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "On: it is back, folded");
            Assert.That(mod.OpenWindows[0].Collapsed, Is.True);

            // the player unfolds it by its title; the fold holds through the next count
            host.ToggleFold(mod.OpenWindows[0]);
            Assert.That(mod.OpenWindows[0].Collapsed, Is.False);
            svc.TakenCount = 4;
            Enter(host, PlainRoom, "Besaid");
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Jecht Spheres: 4/9"));
            Assert.That(mod.OpenWindows[0].Collapsed, Is.False, "the player's click holds");
            Updates(host, 32);
            Assert.That(mod.OpenWindows[0].Collapsed, Is.False);
            host.UnloadAll();
        }

        [Test]
        public void JechtSphereCountActionSaysTheCountAndWhyNot()
        {
            var host = LoadJechtSpheres(out var mod, out var svc);
            host.Fire(ModEvent.Update);
            Assert.That(host.RunAction("jecht-spheres", "count"), Is.Null);
            Assert.That(Toasts(svc, "jecht-spheres"), Is.EqualTo(new[] { "Jecht Spheres: 2/9 found" }));
            Assert.That(svc.ProgressReads, Is.EqualTo(2), "the action reads it again");

            // no game behind it: nothing to count, and the line says so
            svc.ProgressAnswer = 0;
            Assert.That(host.RunAction("jecht-spheres", "count"), Is.Null);
            Assert.That(Toasts(svc, "jecht-spheres"), Has.Count.EqualTo(2));
            Assert.That(Toasts(svc, "jecht-spheres")[1], Does.Contain("no game is running"));
            Assert.That(mod.OpenWindows, Is.Empty, "no count, no window");
            Assert.That(CountLine(mod), Is.EqualTo("Jecht Spheres: not counted yet"));
            host.UnloadAll();
        }
    }
}
