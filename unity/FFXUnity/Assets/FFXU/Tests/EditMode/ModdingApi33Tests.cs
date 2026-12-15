// FFXU (lane B449, auto-sale-marks): mod API 33 tests — ffxu.equip_marks.set / remembered / remember / forget, the
// equip_mark_changed event, and none of it for a mod at API 32 or lower.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.EquipmentMarks;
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
    }
}
