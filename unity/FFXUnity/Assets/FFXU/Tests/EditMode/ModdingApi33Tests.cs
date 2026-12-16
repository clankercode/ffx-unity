// FFXU (lane B449, auto-sale-marks): mod API 33 tests — ffxu.equip_marks.set / remembered / remember / forget, the
// equip_mark_changed event, and none of it for a mod at API 32 or lower.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private sealed class Api33Services : Services, IModEquipMarks, IModEquipGear
        {
            public EquipmentMarksStore EquipMarks { get; }
            public Dictionary<int, GearIdentity> Gear { get; } = new();
            public Api33Services(EquipmentMarksStore store) { EquipMarks = store; }
            public bool TryGetGear(int slot, out GearIdentity gear) => Gear.TryGetValue(slot, out gear);
        }

        [Test]
        public void Api33SetsMarksAndFiresEquipMarkChangedWhileApi32SeesNoneOfIt()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-api33-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new EquipmentMarksStore(dir);
                store.SetSaveIdentity("dev-21");
                var services = new Api33Services(store);
                services.Gear[3] = new GearIdentity(3, new GearFingerprint(101, 0, false, 2, 0x8001, 0xffff, 0xffff, 0xffff));
                services.Gear[9] = new GearIdentity(9, new GearFingerprint(202, 0, true, 3, 0x8002, 0x8003, 0xffff, 0xffff));

                Write("old32", @"
                    ffxu.on('update', function()
                        local ok = pcall(ffxu.on, 'equip_mark_changed', function(ev) end)
                        ffxu.log(string.format('old=%s,%s,%s', tostring(ffxu.equip_marks.set), tostring(ffxu.equip_marks.remembered), tostring(ok)))
                    end)
                ", Toml("old32", 32));

                Write("new33", @"
                    local done = false
                    ffxu.on('equip_mark_changed', function(ev)
                        ffxu.log(string.format('ev=%d,%s,%s', ev.slot, ev.mark, ev.reason))
                    end)
                    ffxu.on('update', function()
                        if done then return end
                        done = true
                        local a = ffxu.equip_marks.set(3, 'sale')
                        local b = ffxu.equip_marks.set(0x5009, 'none')
                        local r1 = ffxu.equip_marks.remembered()
                        local n1, f1, ab1 = #r1, r1[1].name_id, r1[1].abilities[1]
                        local changed = ffxu.equip_marks.forget(r1[1])
                        local n2 = #ffxu.equip_marks.remembered()
                        local added = ffxu.equip_marks.remember({ name_id = 202, owner = 0, is_armor = true, slots = 3, abilities = { 0x8002, 0x8003 } })
                        local r2 = ffxu.equip_marks.remembered()
                        local n3, f2, ro = #r2, r2[1].name_id, pcall(function() r2[1].name_id = 1 end)
                        local again = ffxu.equip_marks.remember({ name_id = 202, owner = 0, is_armor = true, slots = 3, abilities = { 0x8002, 0x8003 } })
                        local n4 = #ffxu.equip_marks.remembered()
                        local bad = pcall(ffxu.equip_marks.set, 3, 'keep')
                        local empty = pcall(ffxu.equip_marks.set, 40, 'sale')
                        ffxu.log(string.format('set=%s,%s n=%d,%d,%d,%d f=%s,%s ab=%d ch=%s add=%s again=%s ro=%s bad=%s empty=%s',
                            tostring(a), tostring(b), n1, n2, n3, n4, tostring(f1), tostring(f2), ab1,
                            tostring(changed), tostring(added), tostring(again), tostring(ro), tostring(bad), tostring(empty)))
                    end)
                ", Toml("new33", 33));

                _services = services;
                var host = Load();
                Assert.That(host.Find("old32").Running, Is.True, host.Find("old32").Error);
                Assert.That(host.Find("new33").Running, Is.True, host.Find("new33").Error);

                host.Fire(ModEvent.Update);
                Assert.That(services.Logs("old32"), Does.Contain("old=nil,nil,false"), "an API 32 mod sees none of API 33");
                Assert.That(services.Logs("new33"), Does.Contain("set=sale,none n=1,0,1,1 f=101,202 ab=32769 ch=true add=true again=false ro=false bad=false empty=false"),
                    "set remembers the piece; remembered, forget and remember work; bad calls throw");
                Assert.That(store.GetMarkBySlot(3), Is.EqualTo(EquipmentMark.ForSale));
                Assert.That(store.RememberedCount, Is.EqualTo(1));
                Assert.That(store.ChangeCount, Is.EqualTo(1), "set(9, 'none') on unmarked gear changed nothing");
                Assert.That(store.GetChange(0).Reason, Is.EqualTo(EquipmentMarkReason.Mod));

                host.FireEquipMarkChanged(3, EquipmentMark.Favourite, EquipmentMarkReason.Mod);
                Assert.That(services.Logs("new33"), Does.Contain("ev=3,favourite,mod"));
                Assert.That(services.Logs("old32"), Does.Not.Contain("ev="), "the event reaches API 33 mods only");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static int CountOf(List<string> lines, string start)
        {
            int n = 0;
            foreach (string line in lines) if (line.StartsWith(start, StringComparison.Ordinal)) n++;
            return n;
        }

        [Test]
        public void Api33AMarkSetInsideAnEquipMarkChangedHandlerIsAnnouncedNextFrameAndNeverLost()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-api33-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new EquipmentMarksStore(dir);
                store.SetSaveIdentity("dev-21");
                var services = new Api33Services(store);
                services.Gear[3] = new GearIdentity(3, new GearFingerprint(101, 0, false, 2, 0x8001, 0xffff, 0xffff, 0xffff));
                services.Gear[9] = new GearIdentity(9, new GearFingerprint(202, 0, true, 3, 0x8002, 0x8003, 0xffff, 0xffff));

                // A handler that marks another piece when the first arrives.
                Write("chain33", @"
                    local done = false
                    ffxu.on('equip_mark_changed', function(ev)
                        ffxu.log(string.format('ev=%d,%s,%s', ev.slot, ev.mark, ev.reason))
                        if ev.slot == 3 then ffxu.equip_marks.set(9, 'favourite') end
                    end)
                    ffxu.on('update', function()
                        if done then return end
                        done = true
                        ffxu.equip_marks.set(3, 'sale')
                    end)
                ", Toml("chain33", 33));

                _services = services;
                var host = Load();
                Assert.That(host.Find("chain33").Running, Is.True, host.Find("chain33").Error);

                host.Fire(ModEvent.Update);
                Assert.That(store.ChangeCount, Is.EqualTo(1), "the mark is queued; no event comes from the call that made it");
                Assert.That(CountOf(services.Logs("chain33"), "ev="), Is.Zero, "no event from inside the call that made the mark");

                host.FirePendingEquipMarks(store);
                Assert.That(services.Logs("chain33"), Does.Contain("ev=3,sale,mod"));
                Assert.That(CountOf(services.Logs("chain33"), "ev="), Is.EqualTo(1), "the handler's own mark waits for the next frame");
                Assert.That(store.ChangeCount, Is.EqualTo(1), "...and is not lost");
                Assert.That(store.GetMarkBySlot(9), Is.EqualTo(EquipmentMark.Favourite), "the handler's mark itself is set at once");

                host.FirePendingEquipMarks(store);
                Assert.That(services.Logs("chain33"), Does.Contain("ev=9,favourite,mod"));
                Assert.That(CountOf(services.Logs("chain33"), "ev="), Is.EqualTo(2));
                Assert.That(store.ChangeCount, Is.Zero, "each mark announced once");

                // Nothing left: a frame with no queued mark fires nothing.
                host.FirePendingEquipMarks(store);
                Assert.That(CountOf(services.Logs("chain33"), "ev="), Is.EqualTo(2));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void Api33AHandlerThatAnswersEveryEventWithAMarkMakesOneEventAFrame()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-api33-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new EquipmentMarksStore(dir);
                store.SetSaveIdentity("dev-22");
                var services = new Api33Services(store);
                services.Gear[3] = new GearIdentity(3, new GearFingerprint(101, 0, false, 2, 0x8001, 0xffff, 0xffff, 0xffff));
                services.Gear[9] = new GearIdentity(9, new GearFingerprint(202, 0, true, 3, 0x8002, 0x8003, 0xffff, 0xffff));

                // Every event sets another mark, which is another event: left alone this would never end.
                Write("pong33", @"
                    local done = false
                    ffxu.on('equip_mark_changed', function(ev)
                        ffxu.log('ev=' .. ev.slot)
                        ffxu.equip_marks.set(ev.slot == 3 and 9 or 3, ev.mark == 'sale' and 'favourite' or 'sale')
                    end)
                    ffxu.on('update', function()
                        if done then return end
                        done = true
                        ffxu.equip_marks.set(3, 'sale')
                    end)
                ", Toml("pong33", 33));

                _services = services;
                var host = Load();
                Assert.That(host.Find("pong33").Running, Is.True, host.Find("pong33").Error);

                host.Fire(ModEvent.Update);
                for (int frame = 1; frame <= 20; frame++)
                {
                    host.BeginFrame();
                    host.FirePendingEquipMarks(store);
                    Assert.That(CountOf(services.Logs("pong33"), "ev="), Is.EqualTo(frame), $"frame {frame}: one event, not a loop");
                    Assert.That(store.ChangeCount, Is.EqualTo(1), $"frame {frame}: one mark waiting for the next frame");
                    Assert.That(host.Find("pong33").Running, Is.True, $"frame {frame}: the mod is within its budget");
                }
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void Api33SettingAMarkNeedsASaveThatIsLoaded()
        {
            // With no game, or on the title, the table still holds the last game's gear: ffxu.equip_marks.set refuses.
            Assert.That(ModRuntime.SaveLoaded(null), Is.False, "no game");
            var s = new Snapshot();
            Assert.That(ModRuntime.SaveLoaded(s), Is.False, "no save block");
            s.Save.Valid = true;
            s.World.Map = PcMenuRouting.TitleMap;
            Assert.That(ModRuntime.SaveLoaded(s), Is.False, "the title");
            s.World.MapChange = true;
            Assert.That(ModRuntime.SaveLoaded(s), Is.True, "a game on its way in");
            s.World.MapChange = false;
            s.World.Map = 0x7a;
            Assert.That(ModRuntime.SaveLoaded(s), Is.True, "in the field");
            s.Save.Valid = false;
            Assert.That(ModRuntime.SaveLoaded(s), Is.False, "the save block gone");
        }
    }
}
