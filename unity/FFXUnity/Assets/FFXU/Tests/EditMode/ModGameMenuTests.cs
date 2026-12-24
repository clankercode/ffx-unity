// FFXU (lane menu-instant-select): mod API 67 tests: ffxu.game_menu, the game's own menu that is up. What a mod reads,
// that its first entry is 1 where the game's row is 0, what is refused before the game is asked, that reading allocates
// nothing, and that the example in docs/modding.md runs.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>The game behind API 67: one menu the test sets, and what was asked of it.</summary>
        private sealed class GameMenuServices : Services, IModGameMenu
        {
            public GameMenuState Menu;
            public string? Refusal;
            public readonly List<string> Asked = new List<string>();

            public bool ReadGameMenu(out GameMenuState menu)
            {
                menu = Menu;
                return menu.Kind != GameMenuKind.None;
            }

            public string? SelectGameMenu(GameMenuKind kind, int row, bool trigger)
            {
                Asked.Add($"{kind} {row} {trigger}");
                return Refusal;
            }
        }

        private static GameMenuState AirshipListAt(int row, int top = 0) => new GameMenuState
        {
            Kind = GameMenuKind.AirshipList, Row = row, Count = 25, Top = top, Visible = 15, Picked = -1, Selectable = true,
        };

        private const string SayGameMenu = @"
            ffxu.on('update', function()
                local s, why = ffxu.game_menu.state()
                if not s then return ffxu.log('none: ' .. why) end
                ffxu.log(string.format('%s %s %d/%d from %d show %d %s %s', tostring(s.open), s.kind, s.index, s.count,
                    s.first, s.visible, tostring(s.selectable), tostring(s.picked)))
            end)";

        private GameMenuServices GameMenus()
        {
            var svc = new GameMenuServices();
            _services = svc;
            return svc;
        }

        /// <summary>Runs <paramref name="call"/> in a mod and gives what it logged of the call's two answers.</summary>
        private string GameMenuSays(string call)
        {
            Write("m67", "ffxu.on('update', function() local a, b = " + call + " ffxu.log(tostring(a) .. ' ' .. tostring(b)) end)",
                Toml("m67", 67));
            var host = Load();
            host.Fire(ModEvent.Update);
            string error = host.Find("m67").Error ?? "", line = error.Length > 0 ? "error: " + error : LastLine(_services, "m67");
            host.UnloadAll();
            return line;
        }

        [Test]
        public void ModGameMenuIsApi67AndReadOnly()
        {
            GameMenus();
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(67));
            Write("old65", "ffxu.on('update', function() ffxu.log(tostring(ffxu.game_menu)) end)", Toml("old65", 65));
            Write("new67", @"ffxu.on('update', function()
                local g = ffxu.game_menu
                ffxu.log(type(g.state) .. type(g.select) .. type(g.trigger) .. tostring((pcall(function() g.state = 1 end))))
            end)", Toml("new67", 67));
            var host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "old65"), Is.EqualTo("nil"));
            Assert.That(LastLine(_services, "new67"), Is.EqualTo("functionfunctionfunctionfalse"));
            host.UnloadAll();
        }

        [Test]
        public void ModGameMenuStateFollowsTheMenuAndCountsFromOne()
        {
            var svc = GameMenus();
            Write("say67", SayGameMenu, Toml("say67", 67));
            var host = Load();
            string Said() { host.Fire(ModEvent.Update); return LastLine(_services, "say67"); }
            Assert.That(Said(), Does.StartWith("none: ").And.Contain("no game menu"));
            svc.Menu = AirshipListAt(0);
            Assert.That(Said(), Is.EqualTo("true airship_list 1/25 from 1 show 15 true nil"));
            svc.Menu = AirshipListAt(24, 10);
            Assert.That(Said(), Is.EqualTo("true airship_list 25/25 from 11 show 15 true nil"));
            svc.Menu = new GameMenuState { Kind = GameMenuKind.AirshipMenu, Row = 2, Count = 3, Visible = 3, Picked = -1, Selectable = true };
            Assert.That(Said(), Is.EqualTo("true airship_menu 3/3 from 1 show 3 true nil"));
            svc.Menu = new GameMenuState { Kind = GameMenuKind.AirshipConfirm, Row = 1, Count = 2, Visible = 2, Picked = 13 };
            Assert.That(Said(), Is.EqualTo("true airship_confirm 2/2 from 1 show 2 false 14"));
            svc.Menu = new GameMenuState { Kind = (GameMenuKind)99, Count = 4, Selectable = true };
            Assert.That(Said(), Does.StartWith("none: "), "a menu of a newer native library is none this one knows");
            svc.Menu = default;
            Assert.That(Said(), Does.StartWith("none: "));
            host.UnloadAll();
        }

        [Test]
        public void ModGameMenuSelectAndTriggerAskForTheEntrysRow()
        {
            var svc = GameMenus();
            svc.Menu = AirshipListAt(3);
            Assert.That(GameMenuSays("ffxu.game_menu.select(1)"), Is.EqualTo("true nil"));
            Assert.That(GameMenuSays("ffxu.game_menu.select(25, { kind = 'airship_list' })"), Is.EqualTo("true nil"));
            Assert.That(GameMenuSays("ffxu.game_menu.trigger(14, {})"), Is.EqualTo("true nil"));
            Assert.That(GameMenuSays("ffxu.game_menu.select(ffxu.game_menu.state().index)"), Is.EqualTo("true nil"));
            Assert.That(svc.Asked, Is.EqualTo(new[]
                { "AirshipList 0 False", "AirshipList 24 False", "AirshipList 13 True", "AirshipList 3 False" }));
            svc.Refusal = "Not during a shared multiplayer battle.";
            Assert.That(GameMenuSays("ffxu.game_menu.trigger(2)"), Is.EqualTo("false " + svc.Refusal), "the game's own reason");
        }

        [Test]
        public void ModGameMenuRefusesBeforeTheGameIsAsked()
        {
            var svc = GameMenus();
            Assert.That(GameMenuSays("ffxu.game_menu.select(1)"), Does.StartWith("false no game menu"));
            svc.Menu = AirshipListAt(3);
            foreach (string index in new[] { "0", "-1", "26", "1e300" })
                foreach (string call in new[] { "select", "trigger" })
                    Assert.That(GameMenuSays($"ffxu.game_menu.{call}({index})"), Is.EqualTo("false the menu has 25 entries"), call + index);
            Assert.That(GameMenuSays("ffxu.game_menu.trigger(1, { kind = 'airship_menu' })"),
                Is.EqualTo("false the menu that is open is airship_list"));
            svc.Menu.Selectable = false;
            Assert.That(GameMenuSays("ffxu.game_menu.trigger(1)"), Is.EqualTo("false the menu is busy"));
            svc.Menu = new GameMenuState { Kind = GameMenuKind.AirshipConfirm, Count = 2, Visible = 2 };
            Assert.That(GameMenuSays("ffxu.game_menu.trigger(1)"), Does.Contain("player's to answer"));
            foreach (string wrong in new[] { "1.5", "0/0", "1/0", "'x'", "nil", "1, 'airship_list'", "1, { kind = 5 }" })
                Assert.That(GameMenuSays($"ffxu.game_menu.trigger({wrong})"), Does.StartWith("error: "), wrong);
            Assert.That(svc.Asked, Is.Empty);
            _services = new Services();
            Assert.That(GameMenuSays("ffxu.game_menu.select(1)"), Does.StartWith("false no game menu"), "no game behind it");
        }

        [Test]
        public void ModGameMenuReadingAnUnchangedMenuMakesNothingNew()
        {
            var svc = GameMenus();
            Write("poll67", @"local last
                ffxu.on('update', function()
                    local s = ffxu.game_menu.state()
                    ffxu.log(tostring(s ~= nil and s == last)) last = s
                end)", Toml("poll67", 67));
            var host = Load();
            var mod = host.Find("poll67");
            foreach (var menu in new[] { AirshipListAt(7), default })
            {
                svc.Menu = menu;
                for (int i = 0; i < 3; i++) host.Fire(ModEvent.Update);
                Assert.That(LastLine(_services, "poll67"), Is.EqualTo(menu.Kind == GameMenuKind.None ? "false" : "true"), "the same table");
                long bytes = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 200; i++) host.GameMenuStateCall(mod);
                    return AllocCounter.Since(before);
                });
                Assert.That(bytes, Is.EqualTo(0), menu.Kind + ": FFXU's side of the call");
            }
            Assert.That(mod.Running, Is.True, mod.Error);
            host.UnloadAll();
        }

        [Test]
        public void ModGameMenuReadingCostsWhatAnyCallCosts()
        {
            // The interpreter allocates for every call into the host, whatever the call does: a poll is held to a call
            // that reads nothing of the game's (912 B an update both, measured; 9,248 B with the kept answer planted away).
            var svc = GameMenus();
            svc.Menu = AirshipListAt(7);
            long PerUpdate(string id, string body)
            {
                Write(id, "ffxu.on('update', function() " + body + " end)", Toml(id, 67));
                var host = Load();
                for (int i = 0; i < 3; i++) host.Fire(ModEvent.Update);
                long bytes = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 200; i++) host.Fire(ModEvent.Update);
                    return AllocCounter.Since(before);
                });
                Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
                host.UnloadAll();
                Directory.Delete(Path.Combine(_dir, id), true);
                return bytes / 200;
            }
            long none = PerUpdate("none67", ""), lookup = PerUpdate("look67", "local f = ffxu.game_menu.state");
            long read = PerUpdate("read67", "local s = ffxu.game_menu.state()"), time = PerUpdate("time67", "local t = os.time()");
            TestContext.WriteLine($"bytes an update: no call {none}, looking the function up {lookup}, state() {read}, os.time() {time}");
            Assert.That(read, Is.LessThanOrEqualTo(time), "no more than os.time()");
        }

        [Test]
        public void ModGameMenuTheExampleInTheDocsRuns()
        {
            var svc = GameMenus();
            string? docs = null;
            for (var up = new DirectoryInfo(UnityEngine.Application.dataPath); up != null && docs == null; up = up.Parent)
            {
                string at = Path.Combine(up.FullName, "docs", "modding.md");
                if (File.Exists(at)) docs = at;
            }
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            string text = File.ReadAllText(docs!).Replace("\r\n", "\n");
            int from = text.IndexOf("\n## API version 67\n", StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            from = text.IndexOf("```lua\n", from, StringComparison.Ordinal) + 7;
            Write("last", text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from), Toml("last", 67));
            var host = Load();
            host.BoundKey("last", "last");
            Assert.That(LastLine(_services, "last"), Does.Contain("no game menu"));
            svc.Menu = AirshipListAt(0);
            host.BoundKey("last", "last");
            Assert.That(LastLine(_services, "last"), Is.EqualTo("asked for entry 25"));
            Assert.That(svc.Asked, Is.EqualTo(new[] { "AirshipList 24 True" }));
            Assert.That(host.Find("last").Running, Is.True, host.Find("last").Error);
            host.UnloadAll();
        }
    }
}
