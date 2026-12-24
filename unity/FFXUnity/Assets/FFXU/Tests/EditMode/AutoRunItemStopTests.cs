// FFXU (lane B564, autorun-item-stop): EditMode tests for the Auto-run Until window's third condition,
// Item count (the bundled smart-autobattle's lib/autorun.lua): the rows it adds and the other conditions
// keep out, the stop rule (below, at and above the goal; an item the party lacks; the goal or the item changed while
// the run is on; a count that drops to nothing), the end by the loot of a battle while its results page holds the run
// (lane B553's pause) and while the battle itself is up, the goal's buttons and typed digits, the typed filter over the
// picker, the choice kept in the mod's store (and an old store's unknown item), and that a running item-condition loop
// allocates nothing per update. And the host's rule for when the bag is re-read for mix_changed.
// The bag here is the tests' own: real item ids, made-up counts and names.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class AutoRunItemStopTests
    {
        private const int Remedy = 0x2001, HiRemedy = 0x2002, PhoenixFeather = 0x2003, Antidote = 0x2004, Elixir = 0x2050;
        private const string Hint = "(type to search)";
        private static readonly string[] ItemRows = { "ar-item", "ar-goal", "ar-goal-steps", "ar-type-hint", "ar-search", "ar-pick" };

        private string _root;
        private string _modsDir;
        private string _dataDir;
        private string _storeDir;
        private string _settingsDir;
        private ModState _state;
        private FakeItemServices _services;

        private static string BundledModRoot =>
            Path.GetFullPath(Path.Combine(Application.streamingAssetsPath, "mods"));

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-b564-" + Guid.NewGuid().ToString("N"));
            _modsDir = Path.Combine(_root, "mods");
            _dataDir = Path.Combine(_root, "mod-data");
            _storeDir = Path.Combine(_root, "mod-stores");
            _settingsDir = Path.Combine(_root, "mod-settings");
            Directory.CreateDirectory(_modsDir);
            Directory.CreateDirectory(_dataDir);
            Directory.CreateDirectory(_storeDir);
            Directory.CreateDirectory(_settingsDir);
            _state = new ModState
            {
                Map = 138, Battle = false, MapName = "Bikanel", Level = "/map/bika/bika03/",
                AutoBattle = true, Control = true, HasLeader = true,
                LeaderX = 10f, LeaderY = 0f, LeaderZ = 20f,
            };
            _services = new FakeItemServices();
            NameFive();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private ModHost CreateHost()
        {
            var host = new ModHost(_services, _state, id => id == "smart-autobattle" ? (bool?)true : null, () => 10.0)
            {
                DataFolder = _dataDir,
                StoreFolder = _storeDir,
                SettingsFolder = _settingsDir,
            };
            host.LoadAll(_modsDir, BundledModRoot);
            return host.BundledRunning();
        }

        /// <summary>Five named items. By name (lower case) they run: antidote, elixir, hi-remedy, phoenix feather, remedy.</summary>
        private void NameFive()
        {
            _services.Names[Remedy] = "Remedy";
            _services.Names[HiRemedy] = "Hi-Remedy";
            _services.Names[PhoenixFeather] = "Phoenix Feather";
            _services.Names[Antidote] = "Antidote";
            _services.Names[Elixir] = "Elixir";
        }

        /// <summary>the party's bag: an item is held when its count is above zero.</summary>
        private void Bag(params (int Id, int Count)[] items)
        {
            _services.Counts.Clear();
            foreach (var (id, count) in items) if (count > 0) _services.Counts[id] = count;
            _services.Version++;
        }

        private static ModWindow FindWindow(ModHost.Mod m, string id)
        {
            foreach (var w in m.OpenWindows) if (w.Id == id) return w;
            return null;
        }

        /// <summary>the auto-run window as the mod last drew it (a redraw re-reads its items in place).</summary>
        private static ModWindow Window(ModHost host) => FindWindow(host.Find("smart-autobattle"), "autorun");

        /// <summary>The index of the item with this id, or -1. Only the window's first <see cref="ModWindow.Count"/> items are live: the host
        /// keeps the rest of its pooled list from a larger redraw, and this window shrinks when the condition
        /// leaves Item count (lane B564).</summary>
        private static int FindItem(ModWindow w, string id)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id == id) return i;
            return -1;
        }

        private static (string Label, string Text) ItemText(ModWindow w, string id)
        {
            int i = FindItem(w, id);
            if (i < 0) return (null, null);
            return (w.Items[i].Text, w.Items[i].Value);
        }

        private static string[] CardTitles(ModWindow w, string id)
        {
            var cards = w.Items[FindItem(w, id)].Cards;
            var titles = new string[cards.Count];
            for (int i = 0; i < cards.Count; i++) titles[i] = cards[i].Title;
            return titles;
        }

        private static int CardRow(ModWindow w, string title)
        {
            var cards = w.Items[FindItem(w, "ar-pick")].Cards;
            for (int i = 0; i < cards.Count; i++) if (cards[i].Title == title) return i + 1;
            return 0;
        }

        private static void AssertNoItemRows(ModWindow w)
        {
            foreach (string id in ItemRows)
                Assert.That(FindItem(w, id), Is.EqualTo(-1), $"{id} is not in the window unless the condition is Item count");
        }

        private static void AssertGoal(ModHost host, string goal) =>
            Assert.That(ItemText(Window(host), "ar-goal"), Is.EqualTo(("Stop at", goal)));

        private static void AssertStatus(ModHost host, string status) =>
            Assert.That(ItemText(Window(host), "ar-status").Text, Is.EqualTo(status));

        /// <summary>the field window with the Item count condition chosen (the third row). Keys typed below
        /// (<see cref="Type"/>) go to this host's window.</summary>
        private ModWindow OpenItems(out ModHost host)
        {
            host = CreateHost();
            _host = host;
            var m = host.Find("smart-autobattle");
            Assert.That(m.Running, Is.True, m.Error);
            var w = Window(host);
            Assert.That(w, Is.Not.Null, "the auto-run window is up in the field with F4 on");
            host.Click(w, FindItem(w, "ar-condition"), 3);
            return Window(host);
        }

        private ModHost _host;

        /// <summary>keys pressed while the pointer is over the window, one after the other in the same instant.</summary>
        /// <remarks>Lane B610: the keys are the Input System's own and their names are what the host sends for them
        /// (<c>ModWindows.Keys</c>: <c>control.keyCode.ToString()</c>), so a test cannot type a name no keyboard gives.</remarks>
        private void Type(params Key[] keys)
        {
            foreach (var key in keys) _host.WindowKey(Window(_host), key.ToString());
        }

        private static void Step(ModHost host, string change)
        {
            var w = Window(host);
            host.ClickTab(w, FindItem(w, "ar-goal-steps"), change);
        }

        private static void Start(ModHost host)
        {
            var w = Window(host);
            host.Click(w, FindItem(w, "ar-toggle"));
        }

        private static string[] TabIds(ModWindow w, string id)
        {
            var tabs = w.Items[FindItem(w, id)].Tabs;
            var ids = new string[tabs.Count];
            for (int i = 0; i < tabs.Count; i++) ids[i] = tabs[i].Id;
            return ids;
        }

        // ---- the rows -------------------------------------------------------------------------------------------

        [Test]
        public void ThirdConditionAddsTheItemRowsAndOnlyItHasThem()
        {
            Bag((Remedy, 12), (Antidote, 3));
            var host = CreateHost();
            var w = Window(host);
            int cond = FindItem(w, "ar-condition");
            Assert.That(w.Items[cond].Rows, Has.Count.EqualTo(3));
            Assert.That(w.Items[cond].Rows[2], Is.EqualTo("Item count"), "the third condition");
            Assert.That(w.Items[cond].Selected, Is.EqualTo(1), "None is the condition until one is chosen");
            AssertNoItemRows(w);

            host.Click(w, cond, 3);
            w = Window(host);
            Assert.That(w.Items[FindItem(w, "ar-condition")].Selected, Is.EqualTo(3));
            int item = FindItem(w, "ar-item"), goal = FindItem(w, "ar-goal"), steps = FindItem(w, "ar-goal-steps");
            int hint = FindItem(w, "ar-type-hint"), search = FindItem(w, "ar-search"), pick = FindItem(w, "ar-pick");
            Assert.That(FindItem(w, "ar-condition"), Is.LessThan(item), "the item's rows come after the condition list");
            Assert.That(item, Is.LessThan(goal));
            Assert.That(goal, Is.LessThan(steps));
            Assert.That(steps, Is.LessThan(hint));
            Assert.That(hint, Is.LessThan(search));
            Assert.That(search, Is.LessThan(pick));

            Assert.That(w.Items[item].Kind, Is.EqualTo(ModItemKind.Row));
            Assert.That((w.Items[item].Text, w.Items[item].Value), Is.EqualTo(("Item", "Antidote ×3")),
                "nothing is picked yet: the party's first item by name, with its count");
            Assert.That(w.Items[goal].Kind, Is.EqualTo(ModItemKind.Row));
            Assert.That((w.Items[goal].Text, w.Items[goal].Value), Is.EqualTo(("Stop at", "99")), "the goal is 99 until set");
            Assert.That(w.Items[steps].Kind, Is.EqualTo(ModItemKind.Tabs));
            Assert.That(TabIds(w, "ar-goal-steps"), Is.EqualTo(new[] { "-10", "-1", "+1", "+10" }));
            Assert.That(w.Items[steps].Tabs[2].Disabled && w.Items[steps].Tabs[3].Disabled, Is.True, "at 99 nothing steps up");
            Assert.That(w.Items[steps].Tabs[0].Disabled || w.Items[steps].Tabs[1].Disabled, Is.False, "and both step down");

            Assert.That((w.Items[search].Text, w.Items[search].Value), Is.EqualTo(("Find", Hint)), "the search line is empty");
            Assert.That(w.Items[pick].Kind, Is.EqualTo(ModItemKind.Cards));
            Assert.That(CardTitles(w, "ar-pick"),
                Is.EqualTo(new[] { "Antidote", "Remedy", "Elixir", "Hi-Remedy", "Phoenix Feather" }),
                "the picker: what the party holds first, then every other named item, by name");
            Assert.That(w.Items[pick].Cards[0].Badge, Is.EqualTo("×3"), "a held item shows its count");
            Assert.That(w.Items[pick].Cards[1].Badge, Is.EqualTo("×12"));
            Assert.That(w.Items[pick].Cards[2].Badge, Is.EqualTo(""), "the rest show none");
            Assert.That(w.Items[pick].Selected, Is.EqualTo(1), "the default item is the picker's first row");
            Assert.That(w.Items[pick].MaxHeight, Is.GreaterThan(0), "the list scrolls inside the window");

            // The other two conditions show none of it.
            host.Click(w, FindItem(w, "ar-condition"), 2);
            AssertNoItemRows(Window(host));
            host.Click(Window(host), FindItem(Window(host), "ar-condition"), 1);
            AssertNoItemRows(Window(host));
        }

        [Test]
        public void AnEmptyBagPicksNothingAndStartSaysSo()
        {
            Bag();
            var w = OpenItems(out var host);
            Assert.That(ItemText(w, "ar-item"), Is.EqualTo(("Item", "(pick an item)")));
            Assert.That(CardTitles(w, "ar-pick"), Is.EqualTo(new[] { "Antidote", "Elixir", "Hi-Remedy", "Phoenix Feather", "Remedy" }),
                "nothing held: every named item, by name");
            Assert.That(w.Items[FindItem(w, "ar-pick")].Selected, Is.EqualTo(0));

            Start(host);
            Assert.That(host.LoopActive, Is.False, "nothing to watch: no run");
            AssertStatus(host, "Stopped: no item picked");
            Assert.That(_services.Toasts, Does.Contain("Auto-run Until: pick an item first"));
        }

        // ---- the stop rule --------------------------------------------------------------------------------------

        [Test]
        public void StopRuleIsBelowAtAboveTheGoal()
        {
            Bag((Remedy, 12));
            var w = OpenItems(out var host);
            host.ClickCard(w, FindItem(w, "ar-pick"), CardRow(w, "Remedy"));
            Assert.That(ItemText(Window(host), "ar-item"), Is.EqualTo(("Item", "Remedy ×12")), "a clicked card is the watched item");
            Type(Key.Digit2, Key.Digit0); // Stop at 20
            AssertGoal(host, "20");
            Start(host);
            Assert.That(host.LoopActive, Is.True, "12 of 20: the run goes on");
            AssertStatus(host, "Running… · Remedy ×12");

            // Below: 19 is not 20. Nothing else that happens to a run is a reason to stop.
            Bag((Remedy, 19));
            host.Fire(ModEvent.MixChanged);
            host.Fire(ModEvent.BattleEnd);
            Assert.That(host.LoopActive, Is.True, "19 of 20: still below");

            // At: the count reaching the goal ends the run and names the item and the count.
            Bag((Remedy, 20));
            host.Fire(ModEvent.MixChanged);
            Assert.That(host.LoopActive, Is.False, "20 of 20: stopped");
            host.PollLoop(); // the loop_changed echo, as in the game
            AssertStatus(host, "Stopped: Remedy ×20");
            Assert.That(ItemText(Window(host), "ar-toggle").Label, Is.EqualTo("Start"));
            Assert.That(_services.Toasts, Does.Contain("Auto-run Until: Remedy ×20"), "the toast names the item and the count");
            Assert.That(_services.Logs("smart-autobattle"),
                Does.Contain("auto-run: stopped (item count: Remedy 20, the goal being 20)"));

            // Above: a stock already past the goal is never run for.
            Bag((Remedy, 25));
            Start(host);
            Assert.That(host.LoopActive, Is.False, "25 is past 20: no run at all");
            AssertStatus(host, "Stopped: Remedy ×25");
        }

        [Test]
        public void AnItemThePartyLacksNeverEndsARun()
        {
            Bag((Remedy, 12));
            var w = OpenItems(out var host);
            host.ClickCard(w, FindItem(w, "ar-pick"), CardRow(w, "Elixir")); // not held
            Assert.That(ItemText(Window(host), "ar-item"), Is.EqualTo(("Item", "Elixir ×0")), "an item the party lacks shows that there is none: ×0");
            Type(Key.Digit1); // the lowest goal there is
            AssertGoal(host, "1");
            Start(host);
            Assert.That(host.LoopActive, Is.True);
            for (int i = 0; i < 3; i++)
            {
                host.Fire(ModEvent.MixChanged); // other items come and go
                host.Fire(ModEvent.BattleEnd);
                Assert.That(host.LoopActive, Is.True, "an item the party lacks (count 0) is below any goal");
            }

            // The first one lands: 1 of 1.
            Bag((Remedy, 12), (Elixir, 1));
            host.Fire(ModEvent.MixChanged);
            Assert.That(host.LoopActive, Is.False);
            AssertStatus(host, "Stopped: Elixir ×1");
        }

        [Test]
        public void LootThatLandsOnTheResultsPageEndsTheRunThere()
        {
            // Lane B553: a won battle's results page holds the run (the battle flag is already off). The loot
            // lands on that page, and the host now reads the bag there (ModRuntime.MixInventoryWanted): the run
            // ends where the stock filled, and nothing walks on when the page closes.
            Bag((Remedy, 12));
            OpenItems(out var host);
            Type(Key.Digit1, Key.Digit3); // Stop at 13
            AssertGoal(host, "13");
            _state.Update = 100;
            Start(host);
            Assert.That(host.LoopActive, Is.True);

            _state.Battle = true; _state.Control = false; _state.Scripted = true;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.True, "a battle pauses the run");
            Assert.That(host.LoopPaused, Is.True);

            _state.Battle = false; _state.Results = true; _state.Control = true;
            host.PollLoop();
            _state.Update += 200;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.True, "the results page holds the run");
            Assert.That(host.LoopPaused, Is.True);

            Bag((Remedy, 13)); // the drop
            host.Fire(ModEvent.MixChanged);
            Assert.That(host.LoopActive, Is.False, "the loot reached the goal: stopped on the results page");
            AssertStatus(host, "Stopped: Remedy ×13");

            _state.Scripted = false; _state.Results = false;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.False, "nothing resumes when the page closes");
            Assert.That(ItemText(Window(host), "ar-toggle").Label, Is.EqualTo("Start"));
        }

        [Test]
        public void StockAlreadyAtTheGoalEndsTheRunAsStartIsPressed()
        {
            // Before lane B564 a condition that held at Start waited for the next change to end the run, and a
            // stock that was full never changed: the run went on for good.
            Bag((Remedy, 12));
            OpenItems(out var host);
            Type(Key.Digit1, Key.Digit2); // Stop at 12, which is what the party holds
            Start(host);
            Assert.That(host.LoopActive, Is.False, "12 of 12: no run");
            host.PollLoop();
            AssertStatus(host, "Stopped: Remedy ×12");
            Assert.That(_services.Toasts, Does.Contain("Auto-run Until: Remedy ×12"));
        }

        [Test]
        public void TheGoalLoweredToTheCountWhileRunningEndsTheRun()
        {
            // The goal's tabs are clicked on the window: the way to change the goal while a run is on. (A digit typed
            // over the window is checked the same way, below; in the game it is the player's own key as well, and the
            // host ends the run for it first: "player took over".)
            Bag((Remedy, 12));
            OpenItems(out var host);
            Start(host); // Stop at 99
            Assert.That(host.LoopActive, Is.True);
            AssertStatus(host, "Running… · Remedy ×12");
            for (int i = 0; i < 8; i++) Step(host, "-10"); // 89, 79, … 19
            AssertGoal(host, "19");
            Assert.That(host.LoopActive, Is.True, "12 is below 19: the run goes on while the goal is above the count");
            AssertStatus(host, "Running… · Remedy ×12");
            Step(host, "-1"); // 18
            Assert.That(host.LoopActive, Is.True);

            // The goal passes the count: the run ends on that click, not at the next loot.
            Step(host, "-10"); // 8
            Assert.That(host.LoopActive, Is.False, "the goal dropped under the count: stopped at once");
            AssertGoal(host, "8");
            host.PollLoop(); // the loop_changed echo, as in the game
            AssertStatus(host, "Stopped: Remedy ×12");
            Assert.That(ItemText(Window(host), "ar-toggle").Label, Is.EqualTo("Start"));
            Assert.That(_services.Toasts, Does.Contain("Auto-run Until: Remedy ×12"),
                "the toast names the item and the count");
            Assert.That(_services.Logs("smart-autobattle"),
                Does.Contain("auto-run: stopped (item count: Remedy 12, the goal being 8)"));

            // Raised again above the count: nothing restarts. A run starts from Start only.
            Step(host, "+10"); // 18
            Step(host, "+10"); // 28
            Assert.That(host.LoopActive, Is.False, "the run stays stopped");
            AssertStatus(host, "Stopped: Remedy ×12");
        }

        [Test]
        public void AGoalTypedWhileRunningIsCheckedTheSameWay()
        {
            // The window's on_key path. In the game the typed key is the player's own too, and the host ends the run
            // for it before this matters; the EditMode host shows the key to the window only, so this pins the mod's
            // half of the rule: whichever way the goal changed, it is checked at once.
            Bag((Remedy, 12));
            OpenItems(out var host);
            Start(host);
            Assert.That(host.LoopActive, Is.True);
            Type(Key.Digit2); // Stop at 2
            AssertGoal(host, "2");
            Assert.That(host.LoopActive, Is.False, "12 is past 2: stopped as the digit lands");
            AssertStatus(host, "Stopped: Remedy ×12");
        }

        [Test]
        public void TheItemChangedWhileRunningIsWatchedFromThenOn()
        {
            Bag((Remedy, 12), (Antidote, 3), (Elixir, 30));
            OpenItems(out var host); // the default item: Antidote, the party's first by name
            Type(Key.Digit2, Key.Digit0); // Stop at 20
            Start(host);
            Assert.That(host.LoopActive, Is.True, "3 of 20: the run goes on");
            AssertStatus(host, "Running… · Antidote ×3");

            // Another item picked while the run is on: it is the one watched from then on.
            host.ClickCard(Window(host), FindItem(Window(host), "ar-pick"), CardRow(Window(host), "Remedy"));
            Assert.That(ItemText(Window(host), "ar-item"), Is.EqualTo(("Item", "Remedy ×12")));
            Assert.That(host.LoopActive, Is.True, "12 of 20: the new item is below the goal: the run goes on");
            AssertStatus(host, "Running… · Remedy ×12");

            // The item watched before fills: not a reason to stop any more.
            Bag((Antidote, 99), (Remedy, 12), (Elixir, 30));
            host.Fire(ModEvent.MixChanged);
            Assert.That(host.LoopActive, Is.True, "only the item watched now is compared with the goal");

            // An item picked that is at the goal already ends the run as it is picked.
            host.ClickCard(Window(host), FindItem(Window(host), "ar-pick"), CardRow(Window(host), "Elixir"));
            Assert.That(host.LoopActive, Is.False, "30 is past 20: stopped as it is picked");
            host.PollLoop();
            AssertStatus(host, "Stopped: Elixir ×30");
            Assert.That(_services.Toasts, Does.Contain("Auto-run Until: Elixir ×30"));
        }

        [Test]
        public void ACountThatDropsToNothingKeepsTheRunGoing()
        {
            // The party uses the stock up (or sells it): the count falls, to nothing. Below the goal is below the goal;
            // the run goes on until the stock is built back to it, and no other count is looked at.
            Bag((Remedy, 12));
            OpenItems(out var host);
            Type(Key.Digit2, Key.Digit0); // Stop at 20
            Start(host);
            Bag((Remedy, 2));
            host.Fire(ModEvent.MixChanged);
            Assert.That(host.LoopActive, Is.True, "2 of 20");
            Bag(); // the last ones used
            host.Fire(ModEvent.MixChanged);
            host.Fire(ModEvent.BattleEnd);
            Assert.That(host.LoopActive, Is.True, "0 of 20: nothing held is not 20");
            Assert.That(ItemText(Window(host), "ar-item"), Is.EqualTo(("Item", "Remedy ×0")),
                "the row says there are none");
            AssertStatus(host, "Running… · Remedy ×0");

            Bag((Remedy, 19), (Antidote, 40));
            host.Fire(ModEvent.MixChanged);
            Assert.That(host.LoopActive, Is.True, "19 of 20; another item's count is not the watched one");
            Bag((Remedy, 20), (Antidote, 40));
            host.Fire(ModEvent.MixChanged);
            Assert.That(host.LoopActive, Is.False, "20 of 20");
            host.PollLoop();
            AssertStatus(host, "Stopped: Remedy ×20");
        }

        [Test]
        public void AStopThatLandsWhileABattleIsUpLeavesNothingHalfStopped()
        {
            // Lane B553 pauses a run through a battle. The loot that fills the stock can land while the battle flag is
            // still up (a Steal; a drop booked before the results page), and the host reads the bag in battle, so the
            // stop lands there. It has to be a whole stop: no owner and no pause left over, nothing that resumes when
            // the battle ends, and the reason kept for the window when the field shows it again.
            Bag((Remedy, 12));
            OpenItems(out var host);
            Type(Key.Digit1, Key.Digit3); // Stop at 13
            _state.Update = 100;
            Start(host);
            Assert.That(host.LoopActive, Is.True);

            _state.Battle = true; _state.Control = false; _state.Scripted = true;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.True);
            Assert.That(host.LoopPaused, Is.True, "the battle holds the run");

            Bag((Remedy, 13)); // the Steal
            host.Fire(ModEvent.MixChanged);
            Assert.That(host.LoopActive, Is.False, "13 of 13: stopped in the battle");
            Assert.That(host.LoopPaused, Is.False, "nothing is paused any more: there is no run");
            Assert.That(host.LoopOwner, Is.Null);
            host.PollLoop(); // the loop_changed echo
            Assert.That(host.LoopLastEnd, Is.EqualTo("stopped"), "the mod's own stop, as the self-test reads it");

            // The battle ends, the results page waits for the player, the field comes back.
            _state.Battle = false; _state.Results = true; _state.Control = true;
            host.PollLoop();
            _state.Update += 200;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.False, "the results page resumes nothing");
            _state.Scripted = false; _state.Results = false;
            host.Fire(ModEvent.BattleEnd);
            host.PollLoop();
            Assert.That(host.LoopActive, Is.False, "nor does the field: the party does not walk on");
            Assert.That(host.LoopPaused, Is.False);
            Assert.That(host.LoopOwner, Is.Null);
            Assert.That(ItemText(Window(host), "ar-toggle").Label, Is.EqualTo("Start"));
            AssertStatus(host, "Stopped: Remedy ×13");
            Assert.That(_services.Toasts, Does.Contain("Auto-run Until: Remedy ×13"), "the toast says why");

            // Nothing was left behind: the next Start is a new run.
            Bag((Remedy, 5));
            host.Fire(ModEvent.MixChanged);
            Start(host);
            Assert.That(host.LoopActive, Is.True, "a new run starts");
            Assert.That(host.LoopPaused, Is.False);
        }

        // ---- the goal and the picker -----------------------------------------------------------------------------

        [Test]
        public void GoalButtonsStepAndStayInsideOneToNinetyNine()
        {
            var w = OpenItems(out var host);
            int steps = FindItem(w, "ar-goal-steps");
            Step(host, "+1");
            AssertGoal(host, "99");
            Step(host, "-1");
            AssertGoal(host, "98");
            Step(host, "-10");
            AssertGoal(host, "88");
            Step(host, "+10");
            AssertGoal(host, "98");
            Step(host, "+10");
            AssertGoal(host, "99");
            w = Window(host);
            Assert.That(w.Items[steps].Tabs[3].Disabled, Is.True, "at 99 the + buttons are disabled");
            Assert.That(w.Items[steps].Tabs[2].Disabled, Is.True);
            Assert.That(w.Items[steps].Tabs[1].Disabled, Is.False, "the - buttons are not");
            Assert.That(w.Items[steps].Tabs[0].Disabled, Is.False);

            Type(Key.Digit1);
            AssertGoal(host, "1");
            Step(host, "-10");
            AssertGoal(host, "1");
            Step(host, "-1");
            AssertGoal(host, "1");
            w = Window(host);
            Assert.That(w.Items[steps].Tabs[0].Disabled, Is.True, "at 1 the - buttons are disabled");
            Assert.That(w.Items[steps].Tabs[1].Disabled, Is.True);
            Assert.That(w.Items[steps].Tabs[2].Disabled, Is.False);
            Assert.That(w.Items[steps].Tabs[3].Disabled, Is.False);
            Step(host, "+10");
            AssertGoal(host, "11");
        }

        [Test]
        public void TheHostNamesKeysAsTheInputSystemDoes()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>("B610Keyboard");
            try
            {
                Assert.That(keyboard.digit3Key.keyCode.ToString(), Is.EqualTo("Digit3"));
                Assert.That(keyboard.numpad3Key.keyCode.ToString(), Is.EqualTo("Numpad3"));
                Assert.That(keyboard.numpadMinusKey.keyCode.ToString(), Is.EqualTo("NumpadMinus"));
                Assert.That(keyboard.minusKey.keyCode.ToString(), Is.EqualTo("Minus"));
            }
            finally { InputSystem.RemoveDevice(keyboard); }
        }

        [Test]
        public void TypedDigitsSetTheGoal()
        {
            OpenItems(out _);
            Type(Key.Digit5);
            AssertGoal(_host, "5");
            Type(Key.Digit0);
            AssertGoal(_host, "50"); // two digits close together are one number
            _state.PlayTime += 10; // seconds of play later: a new number
            Type(Key.Digit7);
            AssertGoal(_host, "7");
            Type(Key.Digit0);
            AssertGoal(_host, "70");
            Type(Key.Digit1);
            AssertGoal(_host, "1"); // a third digit starts the next number (two at most)
            _state.PlayTime += 10;
            Type(Key.Numpad3);
            AssertGoal(_host, "3"); // the number pad types too
            _state.PlayTime += 10;
            Type(Key.Digit0);
            AssertGoal(_host, "3"); // a lone 0 is no goal (1..99)
            _state.PlayTime += 10;
            Type(Key.Digit1, Key.Digit0, Key.Digit5);
            AssertGoal(_host, "5"); // "10", then "5": never above 99
            Type(Key.F4, Key.Enter, Key.LeftShift, Key.Escape);
            AssertGoal(_host, "5"); // other keys are not typing
        }

        [Test]
        public void TypedLettersFilterThePickerAndACardPicks()
        {
            Bag((Remedy, 12), (Antidote, 3));
            var w = OpenItems(out var host);
            Type(Key.E, Key.M);
            Assert.That(ItemText(Window(host), "ar-search"), Is.EqualTo(("Find", "em")));
            Assert.That(CardTitles(Window(host), "ar-pick"), Is.EqualTo(new[] { "Remedy", "Hi-Remedy" }), "held first within the matches");
            Type(Key.X);
            var cards = Window(host).Items[FindItem(Window(host), "ar-pick")].Cards;
            Assert.That(cards, Has.Count.EqualTo(1));
            Assert.That(cards[0].Title, Is.EqualTo("No item matches"));
            Assert.That(cards[0].Muted, Is.True);
            Type(Key.Backspace);
            Assert.That(CardTitles(Window(host), "ar-pick"), Is.EqualTo(new[] { "Remedy", "Hi-Remedy" }));
            Type(Key.Backspace, Key.Backspace);
            Assert.That(ItemText(Window(host), "ar-search"), Is.EqualTo(("Find", Hint)), "the last letter gone: the hint again");
            Assert.That(CardTitles(Window(host), "ar-pick"), Has.Length.EqualTo(5));
            Type(Key.Minus);
            Assert.That(CardTitles(Window(host), "ar-pick"), Is.EqualTo(new[] { "Hi-Remedy" }), "the hyphen is a letter of the search");
            Type(Key.Backspace, Key.Space);
            Assert.That(CardTitles(Window(host), "ar-pick"), Is.EqualTo(new[] { "Phoenix Feather" }), "and so is the space");
            Type(Key.Backspace, Key.NumpadMinus);
            Assert.That(CardTitles(Window(host), "ar-pick"), Is.EqualTo(new[] { "Hi-Remedy" }), "the keypad's hyphen too");

            // A row of the picker clicked is the item watched from then on.
            Type(Key.Backspace);
            host.ClickCard(Window(host), FindItem(Window(host), "ar-pick"), CardRow(Window(host), "Hi-Remedy"));
            Assert.That(ItemText(Window(host), "ar-item"), Is.EqualTo(("Item", "Hi-Remedy ×0")));
            Assert.That(Window(host).Items[FindItem(Window(host), "ar-pick")].Selected, Is.EqualTo(CardRow(Window(host), "Hi-Remedy")),
                "the picker marks the watched item");

            // Under another condition the keys are not typing.
            host.Click(Window(host), FindItem(Window(host), "ar-condition"), 1);
            Type(Key.Q);
            host.Click(Window(host), FindItem(Window(host), "ar-condition"), 3);
            Assert.That(ItemText(Window(host), "ar-search"), Is.EqualTo(("Find", Hint)));
        }

        // ---- kept in the store -----------------------------------------------------------------------------------

        [Test]
        public void TheChoiceIsKeptInTheStoreAndComesBack()
        {
            Bag((Remedy, 12), (HiRemedy, 5));
            var w = OpenItems(out var host);
            host.ClickCard(w, FindItem(w, "ar-pick"), CardRow(w, "Hi-Remedy"));
            Type(Key.Digit5, Key.Digit0);
            AssertGoal(host, "50");

            host.UnloadAll();
            string storePath = Path.Combine(_storeDir, "smart-autobattle" + ModHost.StoreFileSuffix);
            Assert.That(File.Exists(storePath), Is.True, "keep_store wrote the mod's store");
            string json = File.ReadAllText(storePath);
            Assert.That(json, Does.Contain("ar_condition").And.Contain("ar_item").And.Contain("ar_goal"), json);

            var host2 = CreateHost();
            var mod2 = host2.Find("smart-autobattle");
            Assert.That(mod2.Running, Is.True, mod2.Error);
            var w2 = Window(host2);
            Assert.That(w2, Is.Not.Null);
            Assert.That(w2.Items[FindItem(w2, "ar-condition")].Selected, Is.EqualTo(3), "Item count is still the condition");
            Assert.That(ItemText(w2, "ar-item"), Is.EqualTo(("Item", "Hi-Remedy ×5")));
            Assert.That(ItemText(w2, "ar-goal"), Is.EqualTo(("Stop at", "50")));
        }

        /// <summary>
        /// A store file as an older build or a hand edit may have left it, in the host's own JSON (string keys carry
        /// the host's <c>s:</c> prefix; ModHost.Api2's Write and ReadJson).
        /// </summary>
        private void WriteStore(string json) =>
            File.WriteAllText(Path.Combine(_storeDir, "smart-autobattle" + ModHost.StoreFileSuffix), json);

        [TestCase("32767", "an id outside the item table", "(pick an item)", false)]
        [TestCase("\"remedy\"", "a word where the id should be", "(pick an item)", false)]
        // The range is checked before the floor: 8303.6 is above 0x206f, the table's last id, so it is no item.
        [TestCase("8303.6", "a number above the table's last id", "(pick an item)", false)]
        // 8302.6 floors to 0x206e: inside the table, a record the game does not name here.
        [TestCase("8302.6", "an id inside the table that the game does not name", "item 0x206e ×0", true)]
        public void AnOldStoreWithAnOddItemIsHandled(string stored, string what, string row, bool isItem)
        {
            // The choice is read back as it was written. What is not an item is no choice: the window says so and Start
            // is refused with the toast. An id inside the table that the game does not name is shown by its number,
            // with no card for it, and its run goes on as for any item the party lacks. A garbled goal is the default.
            Bag((Remedy, 12));
            WriteStore("{\"s:ar_condition\":3,\"s:ar_item\":" + stored + ",\"s:ar_goal\":\"lots\"}");
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            Assert.That(m.Running, Is.True, m.Error);
            var w = Window(host);
            Assert.That(w, Is.Not.Null, "the window is up: the condition is still Item count");
            Assert.That(w.Items[FindItem(w, "ar-condition")].Selected, Is.EqualTo(3));
            Assert.That(ItemText(w, "ar-item"), Is.EqualTo(("Item", row)), what);
            AssertGoal(host, "99");
            Assert.That(w.Items[FindItem(w, "ar-pick")].Selected, Is.EqualTo(0), "no card is the watched item");

            Start(host);
            if (!isItem)
            {
                Assert.That(host.LoopActive, Is.False, "no run without an item to watch");
                AssertStatus(host, "Stopped: no item picked");
                Assert.That(_services.Toasts, Does.Contain("Auto-run Until: pick an item first"));
            }
            else
            {
                // 0 is below every goal: this run would never stop on its own. One click on a card sets that right.
                Assert.That(host.LoopActive, Is.True, "the goal is 99: the run goes on");
                AssertStatus(host, "Running… · " + row);
            }

            // Picking a card is all it takes, between runs and during one.
            host.ClickCard(Window(host), FindItem(Window(host), "ar-pick"), CardRow(Window(host), "Remedy"));
            Assert.That(ItemText(Window(host), "ar-item"), Is.EqualTo(("Item", "Remedy ×12")));
            if (!isItem) Start(host);
            Assert.That(host.LoopActive, Is.True);
            AssertStatus(host, "Running… · Remedy ×12");
        }

        // ---- the host's list of names (API 53) -------------------------------------------------------------------

        /// <summary>A small mod that logs what it sees of <c>ffxu.mix.item_names</c>: at load and on <c>mix_changed</c>.</summary>
        private void WriteNamesProbe()
        {
            string modDir = Path.Combine(_modsDir, "names-probe");
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "mod.toml"),
                "id = \"names-probe\"\nname = \"Names Probe\"\nversion = \"1\"\napi = 53\nenabled = true\n");
            File.WriteAllText(Path.Combine(modDir, "main.lua"),
                "local function show(tag)\n" +
                "  local list = ffxu.mix.item_names()\n" +
                "  local out = {}\n" +
                "  for i = 1, #list do out[#out + 1] = string.format('0x%04x=%s/%s', list[i].id, list[i].name, list[i].lower) end\n" +
                "  ffxu.log(tag .. ' n=' .. #list .. ' ' .. table.concat(out, ','))\n" +
                "  ffxu.log(tag .. ' same=' .. tostring(rawequal(list, ffxu.mix.item_names())))\n" +
                "  if #list > 0 then\n" +
                "    local ok, why = pcall(function() list[1].name = 'x' end)\n" +
                "    ffxu.log(tag .. ' ro=' .. tostring(ok) .. ' ' .. tostring(why))\n" +
                "  end\n" +
                "end\n" +
                "show('load')\n" +
                "ffxu.on('mix_changed', function() show('again') end)\n");
            modDir = Path.Combine(_modsDir, "names-old");
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "mod.toml"),
                "id = \"names-old\"\nname = \"Names Old\"\nversion = \"1\"\napi = 52\nenabled = true\n");
            File.WriteAllText(Path.Combine(modDir, "main.lua"), "ffxu.log('names=' .. tostring(ffxu.mix.item_names))\n");
        }

        [Test]
        public void ItemNamesIsTheSortedReadOnlyListTheHostKeepsPerLanguage()
        {
            // The lane's live run (local-box, 2026-12-20) chose Item count and the mod was stopped: its on_select ran
            // past the 4 ms event budget, reading one name per item. The names are one host call now (API 53).
            _services.Names.Clear(); // no game loaded yet: nothing is named
            WriteNamesProbe();
            var host = CreateHost();
            Assert.That(host.Find("names-probe").Running, Is.True, host.Find("names-probe").Error);
            Assert.That(_services.Logs("names-probe"), Does.Contain("load n=0 ").And.Contain("load same=false"),
                "no game: an empty list, which is not kept");
            Assert.That(host.Find("names-old").Running, Is.True, host.Find("names-old").Error);
            Assert.That(_services.Logs("names-old"), Does.Contain("names=nil"), "a mod at API 52 does not see API 53");

            NameFive();
            host.Fire(ModEvent.MixChanged);
            string sorted = "again n=5 0x2004=Antidote/antidote,0x2050=Elixir/elixir,0x2002=Hi-Remedy/hi-remedy,"
                + "0x2003=Phoenix Feather/phoenix feather,0x2001=Remedy/remedy";
            var logs = _services.Logs("names-probe");
            Assert.That(logs, Does.Contain(sorted), "every named item by name (lower case), then id; the unnamed 107 are left out");
            Assert.That(logs, Does.Contain("again same=true"), "kept: the same Lua table while the language is the same");
            Assert.That(logs.Any(l => l.StartsWith("again ro=false ", StringComparison.Ordinal)
                && l.Contains("ffxu.mix.item_names()[1] is read-only")), Is.True, "the rows are read-only");

            // The language changes (the host bumps its text version): the list is read again.
            _services.Names[Remedy] = "Zebra Tonic";
            _services.TextVersion++;
            host.Fire(ModEvent.MixChanged);
            Assert.That(_services.Logs("names-probe"),
                Does.Contain(sorted.Replace("0x2001=Remedy/remedy", "0x2001=Zebra Tonic/zebra tonic")));

            // One name for two items: by id.
            _services.Names[PhoenixFeather] = "Antidote";
            _services.TextVersion++;
            host.Fire(ModEvent.MixChanged);
            Assert.That(_services.Logs("names-probe"), Does.Contain(
                "again n=5 0x2003=Antidote/antidote,0x2004=Antidote/antidote,0x2050=Elixir/elixir,0x2002=Hi-Remedy/hi-remedy,"
                + "0x2001=Zebra Tonic/zebra tonic"));
        }

        // ---- one call's work --------------------------------------------------------------------------------------

        /// <summary>
        /// The lane's live run (local-box, 2026-12-20) chose Item count and the mod was stopped: its on_select ran past
        /// the 4 ms event budget. A call is never stopped for time under <see cref="ModBudget.FreeSteps"/> steps,
        /// however loaded the box (lane B91), so with the game's whole item table named — 112 items, a bag of 40 —
        /// every call the window makes stays under it: the first draw, a redraw on an event, typed letters and digits,
        /// a picked card, Start, and the stop.
        /// </summary>
        [Test]
        public void EveryCallStaysUnderTheFreeStepsWithTheWholeItemTableNamed()
        {
            // 112 made-up names in a 5 by 26 grid of letters, so that a typed filter keeps a few and drops the rest.
            for (int i = 0; i < 112; i++) _services.Names[0x2000 + i] = "Thing " + (char)('A' + i / 26) + (char)('a' + i % 26);
            const int Watched = 0x2000 + 62; // "Thing Ck", which the party lacks
            var bag = new (int Id, int Count)[40];
            for (int i = 0; i < bag.Length; i++) bag[i] = (0x2000 + i, 1 + 2 * i);
            Bag(bag);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            Assert.That(m.Running, Is.True, m.Error);
            _host = host; // the typed keys below go to this host's window
            var work = new List<(string What, long Steps)>();
            void Measure(string what)
            {
                work.Add((what, m.BudgetSteps));
                TestContext.WriteLine("B564 steps: {0,6}  {1}", m.BudgetSteps, what);
            }

            var w = Window(host);
            var clock = Stopwatch.StartNew();
            host.Click(w, FindItem(w, "ar-condition"), 3);
            clock.Stop();
            Measure("the first draw: the names read, sorted and drawn");
            TestContext.WriteLine("B564: the first draw took {0:0.00} ms on the test machine", clock.Elapsed.TotalMilliseconds);
            Assert.That(CardTitles(Window(host), "ar-pick"), Has.Length.EqualTo(112));
            Assert.That(ItemText(Window(host), "ar-item"), Is.EqualTo(("Item", "Thing Aa ×1")), "the party's first item by name");

            host.Fire(ModEvent.MixChanged);
            Measure("a redraw on mix_changed");
            Type(Key.Q);
            Measure("a typed letter (the filter)");
            Assert.That(CardTitles(Window(host), "ar-pick"), Has.Length.EqualTo(4));
            Type(Key.Backspace);
            Measure("Backspace");
            host.ClickCard(Window(host), FindItem(Window(host), "ar-pick"), CardRow(Window(host), "Thing Ck"));
            Measure("a picked card");
            Assert.That(ItemText(Window(host), "ar-item"), Is.EqualTo(("Item", "Thing Ck ×0")));
            Type(Key.Digit2, Key.Digit0);
            Measure("typed digits");
            Start(host);
            Measure("Start");
            Assert.That(host.LoopActive, Is.True, "0 of 20: the run goes on");
            host.PollLoop(); // the loop_changed echo
            Measure("the loop_changed echo");
            host.Fire(ModEvent.BattleEnd);
            Measure("battle_end (a forced redraw)");
            Assert.That(host.LoopActive, Is.True);

            _services.Counts[Watched] = 20;
            _services.Version++;
            host.Fire(ModEvent.MixChanged);
            Measure("the stop on mix_changed");
            Assert.That(host.LoopActive, Is.False, "20 of 20: stopped");
            AssertStatus(host, "Stopped: Thing Ck ×20");

            long most = 0;
            string heaviest = "";
            foreach (var (what, steps) in work)
            {
                if (steps > most) { most = steps; heaviest = what; }
            }
            Assert.That(most, Is.LessThan(ModBudget.FreeSteps), heaviest);
        }

        // ---- no per-update work ----------------------------------------------------------------------------------

        [Test]
        public void ARunningItemConditionLoopAllocatesNothingPerUpdate()
        {
            // What one game update costs while the item-count condition's run is on. The mod's side is event-driven: it
            // registers no update or frame handler, so nothing of it runs per update at all. The host's side is what
            // ModRuntime.Tick does each frame for it (ModRuntime.MixEvents): who handles mix_changed, the gate this
            // lane added (ModRuntime.MixInventoryWanted), the bag's read, and PollLoop. The game's own read
            // (FfxGame.MixInventory) needs the native game, which EditMode has not: the fake's read stands in for it
            // here, and the native call's "0 B while the bag is unchanged" is read off the live --mods-alloc-log
            // windows with the run walking (lane B564's logs; the B564 review's REVIEW.md).
            Bag((Remedy, 12));
            OpenItems(out var host);
            Start(host);
            Assert.That(host.LoopActive, Is.True);
            host.PollLoop(); // the start's loop_changed lands here; its allocations are not the poll's own
            Assert.That(host.Handles("smart-autobattle", ModEvent.MixChanged), Is.True, "the mod listens for the bag: nothing polls in the mod");
            Assert.That(host.Handles("smart-autobattle", ModEvent.Update), Is.False, "no update handler (the 0 B/frame rule)");
            Assert.That(host.Handles("smart-autobattle", ModEvent.Frame), Is.False, "no frame handler (the 0 B/frame rule)");

            bool readOnce = false; // the host's _mixInvValid
            int reads = 0; // bag reads in the window being run (LeastBytes runs its lambda again when a collection
            // falls in one, so each window counts its own)
            void SixtyUpdates()
            {
                for (int i = 0; i < 60; i++)
                {
                    _state.Update++;
                    // ModRuntime.MixEvents, as far as the tests reach it: the gate, then the read.
                    if (ModRuntime.MixInventoryWanted(_state.Battle, readOnce, host.Handles(ModEvent.MixChanged)))
                    {
                        reads++;
                        readOnce = _services.ReadMixInventory(out _, out _);
                    }
                    host.PollLoop();
                }
            }

            // The gate's first use in a process loads once what it needs for the whole run (the host class's statics,
            // ModRuntime's among them): the game's boot, not an update's cost. It is measured on its own first, so
            // that the loop is measured clean (lane B562's rule: a later clean window must not hide a lazy path
            // first used inside the window).
            long firstUse = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                SixtyUpdates();
                return AllocCounter.Since(before);
            });
            TestContext.WriteLine("B564: the bag gate's first use in this process, with 60 updates: {0} B", firstUse);

            long alloc = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                reads = 0;
                SixtyUpdates();
                return AllocCounter.Since(before);
            });
            Assert.That(reads, Is.EqualTo(60),
                "the bag was read on every one of the 60 updates: a mod handles mix_changed");
            TestContext.WriteLine("B564: 60 updates of a running item-condition loop, bag read each time: {0} B",
                alloc);
            Assert.That(alloc, Is.EqualTo(0),
                "a running item-condition loop allocates nothing per update: not the mod, "
                + "not the host's bag read for it");
        }

        [Test]
        public void HostReadsTheBagEveryUpdateWhileAModListens()
        {
            // The rule as a pure function (ModRuntime.MixInventoryWanted): in battle and before the first good
            // read as before; on the field only while some mod handles mix_changed. Loot that lands after the battle
            // flag falls was not news until the next battle: a run that waited for a stock fought one battle too many.
            Assert.That(ModRuntime.MixInventoryWanted(true, true, false), Is.True, "in battle, as before");
            Assert.That(ModRuntime.MixInventoryWanted(false, false, false), Is.True, "before the first good read, as before");
            Assert.That(ModRuntime.MixInventoryWanted(false, true, false), Is.False, "no listener: the field is not read, as before");
            Assert.That(ModRuntime.MixInventoryWanted(false, true, true), Is.True, "a mod handles mix_changed: every update");

            var host = CreateHost();
            Assert.That(host.Handles(ModEvent.MixChanged), Is.True, "a bundled mod handles it, so the field's bag changes are news");
        }

        /// <summary>The AutoRunUntilTests fake with the API 28 bag: what the party holds and the game's names for items.</summary>
        private sealed class FakeItemServices : AutoRunUntilTests.FakeLoopServices, IModMix
        {
            public readonly Dictionary<int, int> Counts = new Dictionary<int, int>();
            public readonly Dictionary<int, string> Names = new Dictionary<int, string>();
            public ulong Version;

            public bool ReadMixInventory(out ulong version, out IReadOnlyDictionary<int, int> counts)
            {
                version = Version;
                counts = Counts;
                return true;
            }
            public string ResolveMixItemName(int itemId) => Names.TryGetValue(itemId, out string name) ? name : "";
            public string ResolveMixCommandName(int commandId) => "";
            public int TextVersion = 1; // the language's version: a bump means the names changed
            public int MixTextVersion => TextVersion;
            public MixTableData ReadMixTable() => null;
        }
    }
}
