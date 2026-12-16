// FFXU (lane B460, small-ui-fixes-4): the bundled Airship Helper's "Hide when all destinations are found" setting (the
// owner, 2026-12-16, on the airship bridge): with all 9 found the window no longer opens itself on the airship screen;
// reaching 9/9 while there keeps it until the player leaves; Esc › Mods still opens it by hand; the setting off brings
// back the old behaviour.
using System.IO;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const int AllAirshipFound = 0x07f5, NavMapRoom = 382, BridgeRoom = 194;

        private ModHost LoadAirshipHelper(int mask, out ModHost.Mod mod, out AirshipCheatServices svc)
        {
            svc = new AirshipCheatServices { Allowed = false, Mask = mask };
            _services = svc;
            _state.Map = BridgeRoom;
            _state.PasswordEntry = false;
            var host = new ModHost(_services, _state, id => id == "airship-helper" ? true : (bool?)false);
            host.LoadAll(_dir, Path.Combine(Application.streamingAssetsPath, "mods"));
            mod = host.Find("airship-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        private void EnterRoom(ModHost host, int map)
        {
            _state.Map = map;
            host.Fire(ModEvent.MapLoaded, map, "Airship");
            host.Fire(ModEvent.Update);
        }

        [Test]
        public void AirshipHelperStaysShutOnArrivalWhenAllNineAreFound()
        {
            var host = LoadAirshipHelper(AllAirshipFound, out var mod, out _);
            Assert.That(host.GetModSettingIndex("airship-helper", "hide_when_all_found"), Is.EqualTo(1), "on by default");
            EnterRoom(host, NavMapRoom);
            Assert.That(mod.OpenWindows, Is.Empty, "9/9 on arrival: the window does not show itself");

            // the password screen is the same visit: still shut
            _state.PasswordEntry = true;
            host.Fire(ModEvent.AirshipChanged);
            Assert.That(mod.OpenWindows, Is.Empty);
            _state.PasswordEntry = false;
            host.Fire(ModEvent.AirshipChanged);

            // Esc › Mods opens it by hand
            Assert.That(host.RunAction("airship-helper", "toggle-window"), Is.Null);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "the player can still open it");
            Assert.That(mod.OpenWindows[0].Title, Does.Contain("(9/9)"));
            Assert.That(host.RunAction("airship-helper", "toggle-window"), Is.Null);
            Assert.That(mod.OpenWindows, Is.Empty);
        }

        [Test]
        public void AirshipHelperReachingNineOnTheScreenStaysUntilThePlayerLeaves()
        {
            var host = LoadAirshipHelper(AllAirshipFound & ~(1 << 10), out var mod, out var svc);
            EnterRoom(host, NavMapRoom);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "8/9 on arrival: shown");
            Assert.That(mod.OpenWindows[0].Title, Does.Contain("(8/9)"));

            // the last one found while on the screen: the window stays (folded to its title, as before)
            svc.Mask = AllAirshipFound;
            host.Fire(ModEvent.AirshipChanged);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "9/9 reached on the screen: kept until the player leaves");
            Assert.That(mod.OpenWindows[0].Title, Does.Contain("(9/9)"));
            Assert.That(mod.OpenWindows[0].Collapsed, Is.True);

            // leave, come back: shut
            EnterRoom(host, BridgeRoom);
            Assert.That(mod.OpenWindows, Is.Empty);
            EnterRoom(host, NavMapRoom);
            Assert.That(mod.OpenWindows, Is.Empty, "the next visit with 9/9: the window does not show itself");
        }

        [Test]
        public void AirshipHelperHiddenAtNineShowsAgainWhenFewerAreFoundOnTheScreen()
        {
            // review of B460: a visit that started hidden at 9/9 must not stay hidden when the save on the screen has
            // fewer found (a save with 8/9 loaded on the NavMap: same room, so no new visit starts)
            var host = LoadAirshipHelper(AllAirshipFound, out var mod, out var svc);
            EnterRoom(host, NavMapRoom);
            Assert.That(mod.OpenWindows, Is.Empty, "9/9 on arrival: hidden");

            svc.Mask = AllAirshipFound & ~(1 << 10);
            host.Fire(ModEvent.AirshipChanged);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "8/9 on the screen: the helper shows again");
            Assert.That(mod.OpenWindows[0].Title, Does.Contain("(8/9)"));
        }

        [Test]
        public void AirshipHelperWithTheSettingOffShowsAtNineAsBefore()
        {
            var host = LoadAirshipHelper(AllAirshipFound, out var mod, out _);
            Assert.That(host.SetModSettingIndex("airship-helper", "hide_when_all_found", 0), Is.True);
            Assert.That(host.FormatModSetting("airship-helper", "hide_when_all_found"), Is.EqualTo("Off"));
            EnterRoom(host, NavMapRoom);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "setting off: shown at 9/9, folded to its title");
            Assert.That(mod.OpenWindows[0].Collapsed, Is.True);

            // switched back on while there: takes effect at the next visit
            Assert.That(host.SetModSettingIndex("airship-helper", "hide_when_all_found", 1), Is.True);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "this visit keeps it");
            EnterRoom(host, BridgeRoom);
            EnterRoom(host, NavMapRoom);
            Assert.That(mod.OpenWindows, Is.Empty);

            // switched off while hidden on the screen: it comes back at once
            Assert.That(host.SetModSettingIndex("airship-helper", "hide_when_all_found", 0), Is.True);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
        }
    }
}
