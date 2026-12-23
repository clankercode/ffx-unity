// FFXU (lane B609, mp-place): mod API 65 tests: the game's place index (ffxu.state.place), read together with map_name
// so the two always agree, and absent for a mod at API 64 or lower.
using System;
using System.Collections.Generic;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private int _placeRead;

        /// <summary>The fake names, and no place read yet (the fixture's fields outlive a test).</summary>
        private PlacesPrimerServices Places()
        {
            _placeRead = int.MinValue;
            _state.MapName = "";
            var svc = new PlacesPrimerServices();
            _services = svc;
            return svc;
        }

        /// <summary>One reading of the game's place index, by the runtime's own rule, off the fake names.</summary>
        private void ReadPlace(PlacesPrimerServices svc, int savePlace) => ModPlace.Read(_state, ref _placeRead, savePlace, svc);

        [Test]
        public void ModPlaceIsTheGamesIndexAndNilWithoutOne()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(65));
            var svc = Places();
            Write("where", @"
                ffxu.log('load ' .. type(ffxu.state.place))
                ffxu.on('update', function() ffxu.log(type(ffxu.state.place) .. ' ' .. tostring(ffxu.state.place) .. ' [' .. ffxu.state.map_name .. ']') end)
            ", Toml("where", 65));
            var host = Load();
            Assert.That(host.Find("where").Running, Is.True, host.Find("where").Error);
            Assert.That(_services.Logs("where"), Does.Contain("load nil"), "nothing before the game was read");
            string Now(int savePlace)
            {
                ReadPlace(svc, savePlace);
                host.Fire(ModEvent.Update);
                return LastLine(_services, "where");
            }
            Assert.That(Now(112), Is.EqualTo("number 112 [Area112 - Room112]"));
            Assert.That(Now(0), Is.EqualTo("nil nil []"));
            Assert.That(Now(1), Is.EqualTo("number 1 [Area1 - Room1]"));
            Assert.That(Now(-1), Is.EqualTo("nil nil []"));
            Assert.That(Now(ModHost.MaxPlaceIndex), Does.StartWith("number 1023 "));
            Assert.That(Now(ModHost.MaxPlaceIndex + 1), Is.EqualTo("nil nil []"), "no index ffxu.places.name would refuse");
            host.UnloadAll();
        }

        [Test]
        public void ModPlaceAModAtApi64NeverSeesTheKey()
        {
            var svc = Places();
            const string probe = @"
                ffxu.on('update', function()
                    local listed = false
                    for k in pairs(ffxu.state) do if k == 'place' then listed = true end end
                    ffxu.log(tostring(ffxu.state.place) .. ' ' .. tostring(listed) .. ' ' .. ffxu.state.map_name)
                end)";
            Write("old64", probe, Toml("old64", 64));
            Write("new65", probe, Toml("new65", 65));
            ReadPlace(svc, 112);
            var host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "old64"), Is.EqualTo("nil false Area112 - Room112"));
            Assert.That(LastLine(_services, "new65"), Is.EqualTo("112 true Area112 - Room112"));
            ReadPlace(svc, 5);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "old64"), Is.EqualTo("nil false Area5 - Room5"));
            Assert.That(LastLine(_services, "new65"), Is.EqualTo("5 true Area5 - Room5"));
            Assert.That(host.Find("old64").Running, Is.True, host.Find("old64").Error);
            host.UnloadAll();
        }

        [Test]
        public void ModPlaceAndMapNameAlwaysAgree()
        {
            var svc = Places();
            svc.Unnamed.Add(7);
            Write("agree", @"
                ffxu.on('update', function()
                    local p = ffxu.state.place
                    ffxu.log(tostring(p) .. ' ' .. tostring((p and ffxu.places.name(p) or '') == ffxu.state.map_name) .. ' ' .. ffxu.state.map_name)
                end)
            ", Toml("agree", 65));
            var host = Load();
            string Now(int savePlace)
            {
                ReadPlace(svc, savePlace);
                host.Fire(ModEvent.Update);
                return LastLine(_services, "agree");
            }
            Assert.That(Now(112), Is.EqualTo("112 true Area112 - Room112"));
            Assert.That(Now(113), Is.EqualTo("113 true Area113 - Room113"));
            Assert.That(Now(7), Is.EqualTo("7 true "), "a place the game has no name for is still a place");
            Assert.That(Now(-1), Is.EqualTo("nil true "));
            Assert.That(Now(112), Is.EqualTo("112 true Area112 - Room112"));
            svc.Language = "de";
            _placeRead = int.MinValue; // the runtime asks again when the game's text language changed
            Assert.That(Now(112), Is.EqualTo("112 true Gebiet112 - Raum112"));
            host.UnloadAll();
        }

        [Test]
        public void ModPlaceAnEqualReadAsksForNoNameAndAllocatesNothing()
        {
            var svc = Places();
            ReadPlace(svc, 112);
            int asked = svc.Asked;
            Assert.That(Allocations.Least(() => ReadPlace(svc, 112)), Is.EqualTo(0));
            Assert.That(svc.Asked, Is.EqualTo(asked));
        }
    }
}
