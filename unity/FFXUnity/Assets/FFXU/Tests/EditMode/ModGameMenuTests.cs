// FFXU (lane menu-instant-select): mod API 67 tests: ffxu.game_menu, the game's own menu that is up. What a mod reads,
// that its first entry is 1 where the game's row is 0, what is refused before the game is asked, that reading allocates
// nothing, and that the examples in docs/modding.md run. Lane menu-instant-select-lists: the engine's own menus too.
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
            Kind = GameMenuKind.AirshipList, Row = row, Count = 25, Top = top, Visible = 15, Picked = -1, Selectable = true, Triggerable = true,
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
            Write("old66", "ffxu.on('update', function() ffxu.log(tostring(ffxu.game_menu)) end)", Toml("old66", 66));
            Write("new67", @"ffxu.on('update', function()
                local g = ffxu.game_menu
                ffxu.log(type(g.state) .. type(g.select) .. type(g.trigger) .. tostring((pcall(function() g.state = 1 end))))
            end)", Toml("new67", 67));
            var host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "old66"), Is.EqualTo("nil"));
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
            svc.Menu.Selectable = svc.Menu.Triggerable = false;
            Assert.That(GameMenuSays("ffxu.game_menu.trigger(1)"), Is.EqualTo("false the menu is busy"));
            svc.Menu = new GameMenuState { Kind = GameMenuKind.AirshipConfirm, Count = 2, Visible = 2 };
            Assert.That(GameMenuSays("ffxu.game_menu.trigger(1)"), Does.Contain("player's to answer"));
            foreach (string wrong in new[] { "1.5", "0/0", "1/0", "'x'", "nil", "1, 'airship_list'", "1, { kind = 5 }" })
                Assert.That(GameMenuSays($"ffxu.game_menu.trigger({wrong})"), Does.StartWith("error: "), wrong);
            Assert.That(svc.Asked, Is.Empty);
            _services = new Services();
            Assert.That(GameMenuSays("ffxu.game_menu.select(1)"), Does.StartWith("false no game menu"), "no game behind it");
        }

        private static IEnumerable<GameMenuKind> EveryGameMenu()
        {
            foreach (GameMenuKind kind in Enum.GetValues(typeof(GameMenuKind)))
                if (kind != GameMenuKind.None) yield return kind;
        }

        private static string ModdingDoc()
        {
            for (var up = new DirectoryInfo(UnityEngine.Application.dataPath); up != null; up = up.Parent)
            {
                string at = Path.Combine(up.FullName, "docs", "modding.md");
                if (File.Exists(at)) return File.ReadAllText(at).Replace("\r\n", "\n");
            }
            throw new AssertionException("docs/modding.md above the project");
        }

        /// <summary>The Lua blocks of the API 67 section, in order.</summary>
        private static List<string> GameMenuExamples()
        {
            string text = ModdingDoc();
            int from = text.IndexOf("\n## API version 67\n", StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            int end = text.IndexOf("\n## ", from + 5, StringComparison.Ordinal);
            var blocks = new List<string>();
            for (int at = from; (at = text.IndexOf("```lua\n", at, StringComparison.Ordinal)) >= 0 && at < end;)
            {
                int close = text.IndexOf("```", at += 7, StringComparison.Ordinal);
                blocks.Add(text.Substring(at, close - at));
                at = close + 3;
            }
            return blocks;
        }

        [Test]
        public void ModGameMenuNamesEveryMenuAndTheDocsListThem()
        {
            var svc = GameMenus();
            string docs = ModdingDoc();
            var names = new HashSet<string>();
            foreach (var kind in EveryGameMenu())
            {
                string name = ModHost.GameMenuName(kind);
                Assert.That(name, Does.Match("^[a-z]+(_[a-z]+)*$"), kind.ToString());
                Assert.That(names.Add(name), Is.True, name + ": one menu's");
                Assert.That(docs, Does.Contain("\n| `" + name + "` |"), "docs/modding.md has " + name);
                svc.Menu = new GameMenuState { Kind = kind, Row = 4, Count = 9, Top = 2, Visible = 6, Picked = -1, Selectable = true };
                Assert.That(GameMenuSays("(function() local s = ffxu.game_menu.state() return s.kind .. ' ' .. s.index .. '/' .. s.count .. ' '"
                    + " .. s.first .. '+' .. s.visible, s.picked end)()"), Is.EqualTo(name + " 5/9 3+6 nil"));
            }
            Assert.That(names.Count, Is.EqualTo(22));
        }

        [Test]
        public void ModGameMenuSaysWhatAConfirmMayDo()
        {
            var svc = GameMenus();
            const string both = "(function() local s = ffxu.game_menu.state() return tostring(s.selectable), s.triggerable end)()";
            foreach (var kind in EveryGameMenu())
            {
                if (kind == GameMenuKind.AirshipConfirm) continue;
                string name = ModHost.GameMenuName(kind);
                svc.Menu = new GameMenuState { Kind = kind, Count = 9, Visible = 9, Picked = -1, Selectable = true, Triggerable = true };
                Assert.That(GameMenuSays(both), Is.EqualTo("true true"), name);
                // the native side's word is the one that counts: a menu a Confirm does nothing in, or a dialog's answer
                svc.Menu.Triggerable = false;
                Assert.That(GameMenuSays(both), Is.EqualTo("true false"), name);
                svc.Asked.Clear();
                string refused = GameMenuSays("ffxu.game_menu.trigger(3)");
                Assert.That(refused, Is.EqualTo(kind == GameMenuKind.DialogChoice
                    ? "false the game's question is the player's to answer" : "false a Confirm does nothing in this menu"), name);
                Assert.That(svc.Asked, Is.Empty, name + ": the game is not asked");
                Assert.That(GameMenuSays("ffxu.game_menu.select(3, { kind = '" + name + "' })"), Is.EqualTo("true nil"));
                Assert.That(svc.Asked, Is.EqualTo(new[] { kind + " 2 False" }));
                svc.Menu.Selectable = false;
                foreach (string call in new[] { "select", "trigger" })
                    Assert.That(GameMenuSays("ffxu.game_menu." + call + "(3)"), Is.EqualTo("false the menu is busy"), name);
            }
        }

        [Test]
        public void ModGameMenuStateFollowsWhatTheMenuTakesAndASortsFirstPick()
        {
            var svc = GameMenus();
            Write("can67", @"ffxu.on('update', function()
                local s = ffxu.game_menu.state()
                ffxu.log(tostring(s.selectable) .. ' ' .. tostring(s.triggerable) .. ' ' .. tostring(s.picked))
            end)", Toml("can67", 67));
            var host = Load();
            string Said() { host.Fire(ModEvent.Update); return LastLine(_services, "can67"); }
            svc.Menu = new GameMenuState { Kind = GameMenuKind.ItemSort, Count = 9, Visible = 9, Picked = -1, Selectable = true, Triggerable = true };
            Assert.That(Said(), Is.EqualTo("true true nil"));
            svc.Menu.Triggerable = false;
            Assert.That(Said(), Is.EqualTo("true false nil"), "the kept table is not the old one");
            svc.Menu.Selectable = false;
            Assert.That(Said(), Is.EqualTo("false false nil"));
            svc.Menu.Picked = 6;
            Assert.That(Said(), Is.EqualTo("false false 7"), "the first of the two");
            host.UnloadAll();
        }

        [Test]
        public void ModGameMenuTheDocsOtherExamplesRun()
        {
            var svc = GameMenus();
            var examples = GameMenuExamples();
            Assert.That(examples.Count, Is.EqualTo(3));

            // Home and End: the first and the last entry of whatever is open, confirming nothing
            Write("ends", examples[1], Toml("ends", 67));
            var host = Load();
            host.BoundKey("ends", "last");
            Assert.That(svc.Asked, Is.Empty, "nothing is open");
            svc.Menu = new GameMenuState { Kind = GameMenuKind.Abilities, Row = 3, Count = 31, Visible = 16, Picked = -1, Selectable = true, Triggerable = true };
            host.BoundKey("ends", "last");
            host.BoundKey("ends", "first");
            svc.Menu.Selectable = svc.Menu.Triggerable = false;
            host.BoundKey("ends", "first");
            Assert.That(svc.Asked, Is.EqualTo(new[] { "Abilities 30 False", "Abilities 0 False" }));
            Assert.That(host.Find("ends").Running, Is.True, host.Find("ends").Error);
            host.UnloadAll();
            Directory.Delete(Path.Combine(_dir, "ends"), true);

            // one key from the open Items tab bar to the key items, each step once its menu is up. The live game's order:
            // the main menu's Items entry opens the Use list, never the bar, so the example starts on the bar
            svc.Asked.Clear();
            svc.Menu = default;
            Write("steps", examples[2], Toml("steps", 67));
            host = Load();
            void Update(GameMenuKind kind, bool ready = true, int tabs = 4)
            {
                int count = kind == GameMenuKind.MenuTabs ? tabs : 9;
                svc.Menu = new GameMenuState { Kind = kind, Count = count, Visible = count, Picked = -1, Selectable = ready, Triggerable = ready && kind != GameMenuKind.KeyItems };
                host.Fire(ModEvent.Update);
            }
            Update(GameMenuKind.MenuTabs);
            Assert.That(svc.Asked, Is.Empty, "not before the key");
            host.BoundKey("steps", "keys");
            Update(GameMenuKind.MenuTabs);
            Update(GameMenuKind.MenuTabs, ready: false);
            Update(GameMenuKind.KeyItems, ready: false);
            Update(GameMenuKind.KeyItems);
            Update(GameMenuKind.KeyItems);
            Assert.That(svc.Asked, Is.EqualTo(new[] { "MenuTabs 3 True", "KeyItems 8 False" }));
            // the main menu and the Use list are not its menus, and a shop's bar has no fourth entry
            svc.Asked.Clear();
            host.BoundKey("steps", "keys");
            Update(GameMenuKind.MainMenu);
            Update(GameMenuKind.Items);
            Update(GameMenuKind.MenuTabs, tabs: 3);
            Assert.That(svc.Asked, Is.Empty);
            // a menu that never comes: it gives up, and does nothing when it comes after all
            svc.Asked.Clear();
            host.BoundKey("steps", "keys");
            for (int i = 0; i < 300; i++) Update(GameMenuKind.Equipment);
            Update(GameMenuKind.MenuTabs);
            Assert.That(svc.Asked, Is.Empty);
            Assert.That(host.Find("steps").Running, Is.True, host.Find("steps").Error);
            host.UnloadAll();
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
            Write("last", GameMenuExamples()[0], Toml("last", 67));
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
