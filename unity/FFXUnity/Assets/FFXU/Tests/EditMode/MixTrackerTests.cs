// FFXU (lane B421, mix-tracker): EditMode tests for Rikku's Mix Tracker bundled mod, API 26, MixCatalog,
// WindowDrag clamping & pointer interaction, cheats-off fold/grey, store round-trip, and 0-B steady-state draw.
// Synthetic names only (zero game text).
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class MixTrackerTests
    {
        private string _tempDir, _storeDir, _settingsDir;
        private FakeMixServices _services;
        private ModState _state;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-mix-tracker-" + Guid.NewGuid().ToString("N"));
            _storeDir = Path.Combine(_tempDir, "stores");
            _settingsDir = Path.Combine(_tempDir, "settings");
            Directory.CreateDirectory(_tempDir);
            Directory.CreateDirectory(_storeDir);
            Directory.CreateDirectory(_settingsDir);
            _services = new FakeMixServices();
            _state = new ModState();
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); }
            catch (IOException) { }
        }

        private static string BundledModsDir => Path.Combine(Application.streamingAssetsPath, "mods");

        private ModHost LoadBundled(bool? enableChoice = null)
        {
            var host = new ModHost(_services, _state, id => id == "mix-tracker" ? enableChoice : false)
            {
                StoreFolder = _storeDir,
                SettingsFolder = _settingsDir,
            };
            host.LoadAll(_tempDir, BundledModsDir);
            return host;
        }

        private static MixTableData MakeSyntheticTable()
        {
            // 6 synthetic items (0x2000..0x2005) covering all 6 tiers (S, A, B, C, D, E) with multiple pairs.
            const int n = 6;
            var res = new ushort[n * (n + 1) / 2];
            void Set(int a, int b, ushort cmd)
            {
                int lo = Math.Min(a, b), hi = Math.Max(a, b);
                res[hi * (hi + 1) / 2 + lo] = cmd;
            }
            Set(0, 0, 0x308b); // E tier (same-item pair 0+0)
            Set(0, 1, 0x308c); // D tier
            Set(1, 1, 0x308d); // C tier (same-item pair 1+1)
            Set(0, 2, 0x308e); // B tier
            Set(1, 2, 0x308f); // A tier
            Set(2, 2, 0x3090); // S tier (same-item pair 2+2)
            Set(0, 3, 0x30c6); // S tier (pair 1)
            Set(1, 3, 0x30c6); // S tier (pair 2 — abundant pair test)
            Set(2, 3, 0x30bc); // S tier
            Set(3, 3, 0x30b4); // S tier
            Set(0, 4, 0x30be); // A tier
            Set(1, 4, 0x30b6); // B tier
            Set(2, 4, 0x30a9); // C tier
            Set(3, 4, 0x30ac); // D tier
            Set(4, 4, 0x3095); // E tier
            Set(0, 5, 0x30c4); // S tier
            Set(5, 5, 0x3094); // S tier
            return new MixTableData(n, res);
        }

        private sealed class FakeMixServices : IModServices, IModCheats, IModMix
        {
            public bool CheatsAllowedFlag;
            public MixTableData Table = MakeSyntheticTable();
            public ulong InvVersion = 1;
            public readonly Dictionary<int, int> InvCounts = new Dictionary<int, int>();
            public readonly Dictionary<int, string> ItemNames = new Dictionary<int, string>
            {
                [0x2000] = "Item_Alpha",
                [0x2001] = "Item_Beta",
                [0x2002] = "Item_Gamma",
                [0x2003] = "Item_Delta",
                [0x2004] = "Item_Epsilon",
                [0x2005] = "Item_Zeta",
            };
            public readonly Dictionary<int, string> CmdNames = new Dictionary<int, string>
            {
                [0x308b] = "Mix_E_Base",
                [0x308c] = "Mix_D_Low",
                [0x308d] = "Mix_C_Mid",
                [0x308e] = "Mix_B_Solid",
                [0x308f] = "Mix_A_Strong",
                [0x3090] = "Mix_S_TopDmg",
                [0x3094] = "Mix_S_Status",
                [0x3095] = "Mix_E_Elem",
                [0x30a9] = "Mix_C_Grav",
                [0x30ac] = "Mix_D_Heal",
                [0x30b4] = "Mix_S_FullRev",
                [0x30b6] = "Mix_B_Nul",
                [0x30bc] = "Mix_S_Guard",
                [0x30be] = "Mix_A_DblHp",
                [0x30c4] = "Mix_S_ZeroMp",
                [0x30c6] = "Mix_S_9999",
            };
            public readonly List<string> Logs = new List<string>();
            public readonly List<string> Toasts = new List<string>();
            public int TextVersion = 1;

            public bool CheatsAllowed => CheatsAllowedFlag;
            public long GrantAp(uint mask, uint amount, out string error) { error = "unused"; return 0; }
            public int GrantApResult(long ticket, out string json) { json = ""; return -1; }
            public IReadOnlyList<ModMember> Members() => Array.Empty<ModMember>();

            public MixTableData ReadMixTable() => Table;
            public bool ReadMixInventory(out ulong version, out IReadOnlyDictionary<int, int> counts)
            { version = InvVersion; counts = InvCounts; return true; }
            public string ResolveMixItemName(int itemId) => ItemNames.TryGetValue(itemId, out var s) ? s : $"Item_{itemId:x4}";
            public string ResolveMixCommandName(int commandId) => CmdNames.TryGetValue(commandId, out var s) ? s : $"Cmd_{commandId:x4}";
            public int MixTextVersion => TextVersion;

            public void Log(string modId, string text, bool error) => Logs.Add($"{modId}:{(error ? "ERR:" : "")}{text}");
            public void Toast(string modId, string text, bool error) => Toasts.Add(text);
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => null;
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public string ReadKernelJson(string table, int id, out string error) { error = ""; return null; }
            public string ReadMessage(string document, string key, out string error) { error = ""; return null; }
            public ModFireState ReadFireState() => default;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = ""; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error) { bones = null; sockets = null; kind = ""; error = ""; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error) { frame = default; error = ""; return false; }
        }

        private static ModItem FindItem(ModWindow w, string id)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id == id) return w.Items[i];
            return null;
        }

        // ---- 1. Pure availability rules (0, 1, 2 of the same item + best-pair choice) ------------------------------

        [Test]
        public void AvailabilityHandlesZeroOneTwoOfSameItemAndBestPair()
        {
            var counts = new Dictionary<int, int>
            {
                [0x2000] = 0,
                [0x2001] = 1,
                [0x2002] = 2,
                [0x2003] = 5,
            };
            // Same item: 0 -> false, 1 -> false, 2 -> true
            Assert.That(MixCatalog.CanMake(0x2000, 0x2000, counts), Is.False, "0 of item cannot mix with itself");
            Assert.That(MixCatalog.CanMake(0x2001, 0x2001, counts), Is.False, "1 of item cannot mix with itself (needs 2)");
            Assert.That(MixCatalog.CanMake(0x2002, 0x2002, counts), Is.True, "2 of item can mix with itself");
            Assert.That(MixCatalog.PairStock(0x2002, 0x2002, counts), Is.EqualTo(1));
            Assert.That(MixCatalog.PairStock(0x2003, 0x2003, counts), Is.EqualTo(2));

            // Distinct items
            Assert.That(MixCatalog.CanMake(0x2000, 0x2001, counts), Is.False);
            Assert.That(MixCatalog.CanMake(0x2001, 0x2002, counts), Is.True);
            Assert.That(MixCatalog.PairStock(0x2001, 0x2003, counts), Is.EqualTo(1));

            // Best pair picks higher stock (0x2001 x10 + 0x2003 x5 beats 0x2000 x1 + 0x2003 x5 for 0x30c6)
            counts[0x2000] = 1;
            counts[0x2001] = 10;
            var entries = MixCatalog.Build(MakeSyntheticTable(), counts);
            var s9999 = entries.Find(e => e.ResultId == 0x30c6);
            Assert.That(s9999, Is.Not.Null);
            Assert.That(s9999.TotalPairs, Is.EqualTo(2));
            Assert.That(s9999.AvailablePairs, Is.EqualTo(2));
            Assert.That(s9999.BestPair.ItemA, Is.EqualTo(0x2001));
            Assert.That(s9999.BestPair.ItemB, Is.EqualTo(0x2003));
        }

        // ---- 2. Mix event observation, store round-trip, availability, tier sort -----------------------------------

        [Test]
        public void MixEventRecordsOnceAndRoundTripsAcrossRestartWithTierSortAndAvailability()
        {
            _services.InvCounts[0x2000] = 3; // Alpha x3
            _services.InvCounts[0x2001] = 1; // Beta x1 (cannot do Beta+Beta, can do Alpha+Beta)
            _services.InvCounts[0x2002] = 2; // Gamma x2 (can do Gamma+Gamma -> S tier!)
            _services.InvCounts[0x2003] = 0; // Delta x0 (cannot do Alpha+Delta)
            _state.Battle = true;
            _state.MixMenu = true;

            var host = LoadBundled();
            var mod = host.Find("mix-tracker");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);

            // Initially 0 seen mixes (nothing from the table leaks outside cheat mode).
            host.Fire(ModEvent.MixChanged);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var win = mod.OpenWindows[0];
            Assert.That(win.Title, Does.Contain("0 seen"));
            Assert.That(FindItem(win, "mix-cards"), Is.Null, "no recipes shown before player makes a Mix");

            // Player makes 3 distinct Mixes: E tier (0+0), S tier (2+2), C tier (1+1 — only 1 Beta left so unavailable!),
            // and an unavailable S tier (0+3) + repeats 2+2 once (should increment count, not duplicate).
            host.FireMixUsed(0x2000, 0x2000, 0x308b, 6, "P6", 100, 12.5);
            host.FireMixUsed(0x2002, 0x2002, 0x3090, 6, "P6", 120, 15.0);
            host.FireMixUsed(0x2002, 0x2002, 0x3090, 6, "P6", 140, 18.0); // repeat
            host.FireMixUsed(0x2001, 0x2001, 0x308d, 6, "P6", 160, 20.0); // unavailable (count 1 < 2)
            host.FireMixUsed(0x2000, 0x2003, 0x30c6, 6, "P6", 180, 22.0); // unavailable (Delta count 0)

            var cards = FindItem(win, "mix-cards");
            Assert.That(cards, Is.Not.Null);
            Assert.That(cards.Cards, Has.Count.EqualTo(4), "4 distinct Mix results recorded (repeat merged)");

            // Order: available first (S before E), then unavailable muted (S before C).
            Assert.That(cards.Cards[0].Badge, Is.EqualTo("S"));
            Assert.That(cards.Cards[0].Title, Is.EqualTo("Mix_S_TopDmg"));
            Assert.That(cards.Cards[0].Mark, Is.EqualTo("READY"));
            Assert.That(cards.Cards[0].Muted, Is.False);

            Assert.That(cards.Cards[1].Badge, Is.EqualTo("E"));
            Assert.That(cards.Cards[1].Title, Is.EqualTo("Mix_E_Base"));
            Assert.That(cards.Cards[1].Mark, Is.EqualTo("READY"));
            Assert.That(cards.Cards[1].Muted, Is.False);

            Assert.That(cards.Cards[2].Badge, Is.EqualTo("S"));
            Assert.That(cards.Cards[2].Title, Is.EqualTo("Mix_S_9999"));
            Assert.That(cards.Cards[2].Muted, Is.True);

            Assert.That(cards.Cards[3].Badge, Is.EqualTo("C"));
            Assert.That(cards.Cards[3].Title, Is.EqualTo("Mix_C_Mid"));
            Assert.That(cards.Cards[3].Muted, Is.True, "same-item recipe with count 1 is unavailable/muted");

            // Simulate dragging the window to (240, 88) and unload -> persist store -> reload fresh ModHost!
            host.WindowMoved(win, 240f, 88f);
            host.UnloadAll();

            string storePath = Path.Combine(_storeDir, "mix-tracker" + ModHost.StoreFileSuffix);
            Assert.That(File.Exists(storePath), Is.True, "keep_store wrote mix-tracker.store.json");

            var host2 = LoadBundled();
            var mod2 = host2.Find("mix-tracker");
            Assert.That(mod2.Running, Is.True, mod2.Error);
            host2.Fire(ModEvent.MixChanged);
            Assert.That(mod2.OpenWindows, Has.Count.EqualTo(1));
            var win2 = mod2.OpenWindows[0];
            Assert.That(win2.HasDragPos, Is.True, "remembered window position restored after restart");
            Assert.That(win2.DragX, Is.EqualTo(240f).Within(1f));
            Assert.That(win2.DragY, Is.EqualTo(88f).Within(1f));
            var cards2 = FindItem(win2, "mix-cards");
            Assert.That(cards2, Is.Not.Null);
            Assert.That(cards2.Cards, Has.Count.EqualTo(4), "all 4 seen Mixes persisted across restart");
        }

        // ---- 3. Cheats-off fold/grey and Cheat mode catalog + top S/A callout -------------------------------------

        [Test]
        public void CheatsOffFoldsAndGreysCheatSectionAndCheatsOnShowsTieredCatalog()
        {
            _services.InvCounts[0x2000] = 4;
            _services.InvCounts[0x2001] = 4;
            _services.InvCounts[0x2002] = 4;
            _services.InvCounts[0x2003] = 4;
            _services.CheatsAllowedFlag = false;
            _state.Battle = true;
            _state.MixMenu = true;

            var host = LoadBundled();
            var mod = host.Find("mix-tracker");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.MixChanged);

            var win = mod.OpenWindows[0];
            var modeTabs = FindItem(win, "mode-tabs");
            Assert.That(modeTabs, Is.Not.Null);
            Assert.That(modeTabs.Tabs[1].Disabled, Is.True, "All Mixes tab disabled when cheats are off");

            var cheatSec = FindItem(win, "cheat-section");
            Assert.That(cheatSec, Is.Not.Null);
            Assert.That(cheatSec.Collapsed, Is.True, "cheat section folded while cheats are off");
            Assert.That(cheatSec.Disabled, Is.True, "cheat section greyed/disabled while cheats are off");

            // Turn cheats ON -> fire mix_changed -> switch to All Mixes tab!
            _services.CheatsAllowedFlag = true;
            host.Fire(ModEvent.MixChanged);
            Assert.That(modeTabs.Tabs[1].Disabled, Is.False, "All Mixes tab enabled when cheats are on");

            int modeIdx = win.Items.IndexOf(modeTabs);
            host.ClickTab(win, modeIdx, "all");

            var topCards = FindItem(win, "mix-top-cards");
            Assert.That(topCards, Is.Not.Null, "top available S/A callout shown");
            Assert.That(topCards.Cards.Count, Is.GreaterThanOrEqualTo(2));
            foreach (var tc in topCards.Cards)
            {
                Assert.That(tc.Badge == "S" || tc.Badge == "A", Is.True, "top callout contains only S/A tiers");
                Assert.That(tc.Highlight, Is.True);
            }

            var allCards = FindItem(win, "mix-cards");
            Assert.That(allCards, Is.Not.Null);
            Assert.That(allCards.Cards.Count, Is.EqualTo(16), "all 16 synthetic Mix results listed");
            Assert.That(allCards.Cards[0].Muted, Is.False, "available rows come first");
            Assert.That(allCards.Cards[0].Badge, Is.EqualTo("S"), "S tier comes before lower tiers");

            // Filter by tier "E"
            var tierTabs = FindItem(win, "tier-tabs");
            Assert.That(tierTabs, Is.Not.Null);
            host.ClickTab(win, win.Items.IndexOf(tierTabs), "E");
            var eCards = FindItem(win, "mix-cards");
            Assert.That(eCards.Cards, Has.Count.EqualTo(2));
            foreach (var ec in eCards.Cards) Assert.That(ec.Badge, Is.EqualTo("E"));

            // Turning cheats back OFF immediately returns to Seen view with cheat section folded & greyed.
            _services.CheatsAllowedFlag = false;
            host.Fire(ModEvent.MixChanged);
            var secOff = FindItem(win, "cheat-section");
            Assert.That(secOff, Is.Not.Null);
            Assert.That(secOff.Collapsed && secOff.Disabled, Is.True);
        }

        // ---- 4. WindowDrag pure clamp & ModWindows live pointer drag / click-to-collapse ---------------------------

        [Test]
        public void WindowDragClampsInsideViewportAcrossAspectRatiosAndUiScales()
        {
            // 16:9 100% (1280x720)
            var p1 = WindowDrag.Clamp(new Vector2(-200, -50), new Vector2(440, 360), new Vector2(1280, 720));
            Assert.That(p1.x, Is.EqualTo(8f));
            Assert.That(p1.y, Is.EqualTo(8f));

            var p2 = WindowDrag.Clamp(new Vector2(2000, 1000), new Vector2(440, 360), new Vector2(1280, 720));
            Assert.That(p2.x, Is.EqualTo(1280f - 440f - 8f));
            Assert.That(p2.y, Is.EqualTo(720f - 360f - 8f));

            // 21:9 85% (~2016x847)
            var p3 = WindowDrag.Step(new Vector2(100, 40), new Vector2(150, 50), new Vector2(1950, 600),
                new Vector2(440, 360), new Vector2(2016, 847));
            Assert.That(p3.x, Is.EqualTo(2016f - 440f - 8f));
            Assert.That(p3.y, Is.EqualTo(847f - 360f - 8f));

            // Compact 150% UI scale (853x480) where window taller than viewport: title bar must stay reachable!
            var p4 = WindowDrag.Clamp(new Vector2(20, 900), new Vector2(440, 520), new Vector2(853, 480));
            Assert.That(p4.y, Is.LessThanOrEqualTo(480f - WindowDrag.DefaultMinVisible));
            Assert.That(p4.y, Is.GreaterThanOrEqualTo(8f));

            // Threshold check: 2px is click, 6px is drag
            Assert.That(WindowDrag.MovedPastThreshold(new Vector2(10, 10), new Vector2(12, 11)), Is.False);
            Assert.That(WindowDrag.MovedPastThreshold(new Vector2(10, 10), new Vector2(16, 10)), Is.True);
        }

        [Test]
        public void ModWindowsDragsByTitleClampsAndFoldsOnShortClick()
        {
            _state.Battle = true;
            _state.MixMenu = true;
            var host = LoadBundled();
            host.Fire(ModEvent.MixChanged);
            var win = host.Find("mix-tracker").OpenWindows[0];

            using (var panel = new ModdingTests.ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: 1.0, paused: false);
                var root = views.RootOfForTest(win);
                Assert.That(root, Is.Not.Null);
                var title = root[0] as Label;
                Assert.That(title, Is.Not.Null);
                Assert.That(title.pickingMode, Is.EqualTo(PickingMode.Position));

                // Short click (< 4px) on draggable + collapsible title folds the body without setting HasDragPos.
                using (var down = PointerDownEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDown, button = 0, mousePosition = new Vector2(40, 20) }))
                { down.target = title; title.SendEvent(down); }
                using (var up = PointerUpEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseUp, button = 0, mousePosition = new Vector2(41, 20) }))
                { up.target = title; title.SendEvent(up); }
                Assert.That(win.Collapsed, Is.True, "short click folds draggable+collapsible window");
                Assert.That(win.HasDragPos, Is.False, "short click does not start a drag");

                // Unfold back
                using (var down = PointerDownEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDown, button = 0, mousePosition = new Vector2(40, 20) }))
                { down.target = title; title.SendEvent(down); }
                using (var up = PointerUpEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseUp, button = 0, mousePosition = new Vector2(40, 20) }))
                { up.target = title; title.SendEvent(up); }
                Assert.That(win.Collapsed, Is.False);

                // Drag >= 4px moves the window and invokes on_move (saved into ffxu.store.pos).
                using (var down = PointerDownEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDown, button = 0, mousePosition = new Vector2(40, 20) }))
                { down.target = title; title.SendEvent(down); }
                using (var move = PointerMoveEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDrag, button = 0, mousePosition = new Vector2(240, 120) }))
                { move.target = title; title.SendEvent(move); }
                using (var up = PointerUpEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseUp, button = 0, mousePosition = new Vector2(240, 120) }))
                { up.target = title; title.SendEvent(up); }
                Assert.That(win.HasDragPos, Is.True, "drag sets window's custom position");
                Assert.That(win.Collapsed, Is.False, "drag does not toggle collapse");
            }
        }

        // ---- 5. Mod API 26 gate (API 25 mod sees none of API 26) ---------------------------------------------------

        [Test]
        public void Api25ModDoesNotSeeApi26MixApiOrWindowFeatures()
        {
            string modDir = Path.Combine(_tempDir, "old-api25");
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "mod.toml"),
                "id = \"old-api25\"\nname = \"Old25\"\nversion = \"1.0\"\napi = 25\nenabled = true\ncheats = true\n");
            File.WriteAllText(Path.Combine(modDir, "main.lua"),
                "ffxu.log('mix=' .. tostring(ffxu.mix))\n" +
                "ffxu.log('scroll=' .. tostring(ffxu.ui.scroll))\n" +
                "ffxu.log('mix_menu=' .. tostring(ffxu.state.mix_menu))\n" +
                "ffxu.log('on_mix=' .. tostring(pcall(ffxu.on, 'mix_used', function() end)))\n" +
                "ffxu.ui.window('w', { title = 'Old', draggable = true, max_height = 200, items = { {'text', 'hi'} } })\n" +
                "ffxu.log('tabs=' .. tostring(pcall(function() ffxu.ui.window('w2', { items = { {'tabs', {}} } }) end)))\n");

            var host = new ModHost(_services, _state);
            host.LoadAll(_tempDir);
            var m = host.Find("old-api25");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(_services.Logs, Does.Contain("old-api25:mix=nil"));
            Assert.That(_services.Logs, Does.Contain("old-api25:scroll=nil"));
            Assert.That(_services.Logs, Does.Contain("old-api25:mix_menu=nil"));
            Assert.That(_services.Logs, Does.Contain("old-api25:on_mix=false"));
            Assert.That(_services.Logs, Does.Contain("old-api25:tabs=false"));
            Assert.That(m.OpenWindows[0].Draggable, Is.False, "API 25 window ignores draggable");
            Assert.That(m.OpenWindows[0].MaxHeight, Is.EqualTo(0f), "API 25 window ignores max_height");
        }

        // ---- 6. Tiers cover all 64 Mix command IDs (0x308b..0x30ca) with zero game text ----------------------------

        [Test]
        public void TiersTableCoversAll64MixCommandIds()
        {
            string tiersSrc = File.ReadAllText(Path.Combine(BundledModsDir, "mix-tracker", "tiers.lua"));
            for (int cid = 0x308b; cid <= 0x30ca; cid++)
            {
                string hex = $"[0x{cid:x4}]";
                Assert.That(tiersSrc, Does.Contain(hex), $"tiers.lua missing Mix command {hex}");
            }
        }

        // ---- 7. Zero per-frame allocation on steady battle frames --------------------------------------------------

        [Test]
        public void SteadyBattleFramesAllocateZeroBytes()
        {
            _services.InvCounts[0x2000] = 5;
            _services.InvCounts[0x2002] = 5;
            _state.Battle = true;
            _state.MixMenu = true;
            var host = LoadBundled();
            var mod = host.Find("mix-tracker");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.FireMixUsed(0x2002, 0x2002, 0x3090, 6, "P6", 10, 5.0);
            host.Fire(ModEvent.MixChanged);

            // Confirm mix-tracker registers zero update/frame handlers.
            Assert.That(host.Handles(ModEvent.Update), Is.False, "mix-tracker must not register an update handler");
            Assert.That(host.Handles(ModEvent.Frame), Is.False, "mix-tracker must not register a frame handler");

            using (var panel = new ModdingTests.ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                // Warm-up frames (layout + initial draw)
                for (int i = 0; i < 4; i++)
                    views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: 1.0 + i * 0.016, paused: false);

                double t = 2.0;
                long bytes = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 30; f++)
                    {
                        t += 0.016;
                        host.BeginFrame();
                        views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: t, paused: false);
                    }
                    return AllocCounter.Since(before);
                });
                Assert.That(bytes, Is.EqualTo(0L), $"steady battle frames with Mix Tracker open allocated {bytes} B over 30 frames");
            }
        }
    }
}
