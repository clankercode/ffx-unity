// FFXU (lane B391, equip-marks): mod API 21 tests — read-only ffxu.equip_marks (.get, .all, .counts),
// API 20 isolation, read-only table enforcement, and live updates on mark change.
using System;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.EquipmentMarks;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private sealed class EquipMarksServices : Services, IModEquipMarks
        {
            public EquipmentMarksStore EquipMarks { get; }
            public EquipMarksServices(EquipmentMarksStore store) { EquipMarks = store; }
        }

        [Test]
        public void Api21ExposesReadOnlyEquipMarksAndHidesThemFromApi20Mods()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-api21-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new EquipmentMarksStore(dir);
                store.SetSaveIdentity("dev-15");
                var sword = new GearIdentity(3, new GearFingerprint(101, 0, false, 2, 0x8001, 0xffff, 0xffff, 0xffff));
                var shield = new GearIdentity(9, new GearFingerprint(202, 0, true, 3, 0x8002, 0x8003, 0xffff, 0xffff));
                store.SetMark(in sword, EquipmentMark.ForSale);
                store.SetMark(in shield, EquipmentMark.Favourite);

                Write("old20", @"
                    ffxu.on('update', function()
                        ffxu.log('old=' .. tostring(ffxu.equip_marks))
                    end)
                ", Toml("old20", 20));

                Write("new21", @"
                    ffxu.on('update', function()
                        local c = ffxu.equip_marks.counts()
                        local s1 = ffxu.equip_marks.get(3)
                        local s2 = ffxu.equip_marks.get(0x5009)
                        local s3 = ffxu.equip_marks.get(5)
                        local all = ffxu.equip_marks.all()
                        local roOk = not pcall(function() c.sale = 99 end)
                        local roEntry = not pcall(function() all[1].mark = 'none' end)
                        local lastAb = (#all > 0) and #all[#all].abilities or 0
                        ffxu.log(string.format('c=%d/%d/%d g=%s,%s,%s n=%d ro=%s,%s ab=%d',
                            c.sale, c.favourite, c.total,
                            tostring(s1), tostring(s2), tostring(s3),
                            #all, tostring(roOk), tostring(roEntry), lastAb))
                    end)
                ", Toml("new21", 21));

                var services = new EquipMarksServices(store);
                _services = services;
                var host = Load();
                Assert.That(host.Find("old20").Running, Is.True, host.Find("old20").Error);
                Assert.That(host.Find("new21").Running, Is.True, host.Find("new21").Error);

                host.Fire(ModEvent.Update);
                Assert.That(services.Logs("old20"), Does.Contain("old=nil"), "API 20 mod does not see ffxu.equip_marks");
                Assert.That(services.Logs("new21"), Does.Contain("c=1/1/2 g=sale,favourite,nil n=2 ro=true,true ab=2"),
                    "API 21 mod reads marks, supports 0x5000+slot, and enforces read-only tables");

                // Mutating marks invalidates cache on next tick.
                store.SetMark(in sword, EquipmentMark.None);
                host.Fire(ModEvent.Update);
                Assert.That(services.Logs("new21"), Does.Contain("c=0/1/1 g=nil,favourite,nil n=1 ro=true,true ab=2"));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
