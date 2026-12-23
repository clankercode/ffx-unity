// FFXU (lane B609, mp-place): mod API 65 tests: the game's place index (ffxu.state.place), read together with map_name
// so the two always agree, and absent for a mod at API 64 or lower.
using System;
using System.Collections.Generic;
using System.IO;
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

        [Test]
        public void ModPlaceChangedSaysTheNewAndTheOldPlaceOnceAChange()
        {
            var svc = Places();
            Write("ev", @"
                ffxu.on('place_changed', function(...)
                    local now, old = ...
                    ffxu.log('ev ' .. select('#', ...) .. ' ' .. tostring(now) .. ' ' .. tostring(old) .. ' ' .. tostring(ffxu.state.place) .. ' [' .. ffxu.state.map_name .. ']')
                end)
            ", Toml("ev", 65));
            var host = Load();
            Assert.That(host.Find("ev").Running, Is.True, host.Find("ev").Error);
            List<string> Said() => _services.Logs("ev").FindAll(l => l.StartsWith("ev ", StringComparison.Ordinal));
            void Frame(int savePlace) { ReadPlace(svc, savePlace); host.PollPlace(); host.PollPlace(); }
            host.PollPlace();
            Frame(-1);
            Frame(0);
            Assert.That(Said(), Is.Empty, "no place, as when the mod loaded");
            Frame(112);
            Frame(112);
            Frame(113);
            Frame(0);
            Frame(-1);
            Frame(5);
            Assert.That(Said(), Is.EqualTo(new[]
            {
                "ev 2 112 nil 112 [Area112 - Room112]", "ev 2 113 112 113 [Area113 - Room113]",
                "ev 2 nil 113 nil []", "ev 2 5 nil 5 [Area5 - Room5]",
            }), "once a change, the new place first, the state already the new one");
            svc.Language = "de";
            _placeRead = int.MinValue;
            Frame(5);
            Assert.That(Said().Count, Is.EqualTo(4), "another text language is the same place");
            Assert.That(_state.MapName, Is.EqualTo("Gebiet5 - Raum5"));
            host.UnloadAll();
        }

        [Test]
        public void ModPlaceChangedIsRefusedBelowApi65AndCountsWithoutAHandler()
        {
            var svc = Places();
            const string lua = "ffxu.on('place_changed', function(now, old) ffxu.log('ev ' .. tostring(now) .. ' ' .. tostring(old)) end)";
            Write("old", lua, Toml("old", 64));
            Write("late", @"
                local function say(now, old) ffxu.log('ev ' .. tostring(now) .. ' ' .. tostring(old)) end
                ffxu.on('update', function() ffxu.on('place_changed', say) end)
            ", Toml("late", 65));
            var host = Load();
            Assert.That(host.Find("old").Running, Is.False);
            Assert.That(host.Find("old").Error, Does.Contain("place_changed").And.Contain("API 65"));
            ReadPlace(svc, 112);
            host.PollPlace(); // nobody listens yet
            host.Fire(ModEvent.Update);
            host.PollPlace();
            Assert.That(LastLine(_services, "late"), Does.Not.StartWith("ev "), "a change before the handler is not told later");
            ReadPlace(svc, 5);
            host.PollPlace();
            Assert.That(LastLine(_services, "late"), Is.EqualTo("ev 5 112"));
            host.UnloadAll();
        }

        private const string SayPlace = @"
            ffxu.log('load ' .. tostring(ffxu.state.place) .. ' [' .. ffxu.state.map_name .. ']')
            ffxu.on('place_changed', function(now, old) ffxu.log('ev ' .. tostring(now) .. ' ' .. tostring(old)) end)";

        [Test]
        public void ModPlaceAReloadedModHasThePlaceAtOnceAndNoEventForIt()
        {
            var svc = Places();
            Write("again", SayPlace, Toml("again", 65));
            var host = Load();
            ReadPlace(svc, 112);
            host.PollPlace();
            Assert.That(LastLine(_services, "again"), Is.EqualTo("ev 112 nil"));
            Assert.That(host.Reload("again").Running, Is.True);
            Assert.That(LastLine(_services, "again"), Is.EqualTo("load 112 [Area112 - Room112]"));
            ReadPlace(svc, 112);
            host.PollPlace();
            Assert.That(LastLine(_services, "again"), Does.StartWith("load "), "the place it loaded in is no change");
            ReadPlace(svc, 5);
            host.PollPlace();
            Assert.That(LastLine(_services, "again"), Is.EqualTo("ev 5 112"));
            host.UnloadAll();
        }

        [Test]
        public void ModPlaceIsForgottenWhileModsAreOff()
        {
            var svc = Places();
            Write("off", SayPlace, Toml("off", 65));
            var host = Load();
            ReadPlace(svc, 112);
            host.PollPlace();
            // what ModRuntime.TurnOff does, then the player walks on and mods go on again
            host.UnloadAll();
            ModPlace.Reset(_state, out _placeRead);
            host.PollPlace();
            host.LoadAll(_dir);
            Assert.That(LastLine(_services, "off"), Is.EqualTo("load nil []"), "not the place it was in when mods went off");
            ReadPlace(svc, 112);
            host.PollPlace();
            Assert.That(LastLine(_services, "off"), Is.EqualTo("ev 112 nil"), "the same place is read again too");
            host.UnloadAll();
        }

        [Test]
        public void ModPlaceTheExampleInTheDocsRuns()
        {
            var svc = Places();
            // up from the project: a mirror of it (tools/unity.sh) lies deeper in the checkout than the project does
            string docs = null;
            for (var up = new DirectoryInfo(UnityEngine.Application.dataPath); up != null && docs == null; up = up.Parent)
            {
                string at = Path.Combine(up.FullName, "docs", "modding.md");
                if (File.Exists(at)) docs = at;
            }
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            string text = File.ReadAllText(docs).Replace("\r\n", "\n");
            int from = text.IndexOf("\n## API version 65\n", StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            from = text.IndexOf("```lua\n", from, StringComparison.Ordinal) + 7;
            Write("say", text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from), Toml("say", 65));
            var host = Load();
            Assert.That(host.Find("say").Running, Is.True, host.Find("say").Error);
            Assert.That(_services.Logs("say"), Does.Contain("no place"));
            ReadPlace(svc, 112);
            host.PollPlace();
            Assert.That(LastLine(_services, "say"), Is.EqualTo("place 112: Area112 - Room112"));
            ReadPlace(svc, 0);
            host.PollPlace();
            Assert.That(LastLine(_services, "say"), Is.EqualTo("no place"));
            Assert.That(host.Find("say").Running, Is.True, host.Find("say").Error);
            host.UnloadAll();
        }
    }
}
