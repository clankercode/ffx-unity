// FFXU (lane B421, mix-tracker): EditMode tests for Rikku's Mix Tracker bundled mod, API 28, MixCatalog,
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
            public readonly List<int> ResolvedItemIds = new List<int>();
            public readonly List<int> ResolvedCommandIds = new List<int>();
            public int TextVersion = 1;

            public bool CheatsAllowed => CheatsAllowedFlag;
            public long GrantAp(uint mask, uint amount, out string error) { error = "unused"; return 0; }
            public int GrantApResult(long ticket, out string json) { json = ""; return -1; }
            public IReadOnlyList<ModMember> Members() => Array.Empty<ModMember>();

            public MixTableData ReadMixTable() => Table;
            public bool ReadMixInventory(out ulong version, out IReadOnlyDictionary<int, int> counts)
            { version = InvVersion; counts = InvCounts; return true; }
            public string ResolveMixItemName(int itemId) { ResolvedItemIds.Add(itemId); return ItemNames.TryGetValue(itemId, out var s) ? s : $"Item_{itemId:x4}"; }
            public string ResolveMixCommandName(int commandId) { ResolvedCommandIds.Add(commandId); return CmdNames.TryGetValue(commandId, out var s) ? s : $"Cmd_{commandId:x4}"; }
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

        // ---- 5. Mod API 28 gate (API 27 mod sees none of API 28) ---------------------------------------------------

        [Test]
        public void Api27ModDoesNotSeeApi28MixApiOrWindowFeatures()
        {
            string modDir = Path.Combine(_tempDir, "old-api27");
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "mod.toml"),
                "id = \"old-api27\"\nname = \"Old27\"\nversion = \"1.0\"\napi = 27\nenabled = true\ncheats = true\n");
            File.WriteAllText(Path.Combine(modDir, "main.lua"),
                "ffxu.log('mix=' .. tostring(ffxu.mix))\n" +
                "ffxu.log('scroll=' .. tostring(ffxu.ui.scroll))\n" +
                "ffxu.log('mix_menu=' .. tostring(ffxu.state.mix_menu))\n" +
                "ffxu.log('on_mix=' .. tostring(pcall(ffxu.on, 'mix_used', function() end)))\n" +
                "ffxu.ui.window('w', { title = 'Old', draggable = true, max_height = 200, items = { {'text', 'hi'} } })\n" +
                "ffxu.log('tabs=' .. tostring(pcall(function() ffxu.ui.window('w2', { items = { {'tabs', {}} } }) end)))\n");

            var host = new ModHost(_services, _state);
            host.LoadAll(_tempDir);
            var m = host.Find("old-api27");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(_services.Logs, Does.Contain("old-api27:mix=nil"));
            Assert.That(_services.Logs, Does.Contain("old-api27:scroll=nil"));
            Assert.That(_services.Logs, Does.Contain("old-api27:mix_menu=nil"));
            Assert.That(_services.Logs, Does.Contain("old-api27:on_mix=false"));
            Assert.That(_services.Logs, Does.Contain("old-api27:tabs=false"));
            Assert.That(m.OpenWindows[0].Draggable, Is.False, "API 27 window ignores draggable");
            Assert.That(m.OpenWindows[0].MaxHeight, Is.EqualTo(0f), "API 27 window ignores max_height");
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
        // ---- 8. Per-section cheats = true on ffxu.menu.section (B415/B421 shape) ----------------------------------

        [Test]
        public void MenuSectionCheatsOptionFoldsAndGreysOnlyTheCheatSectionWhenCheatsAreOff()
        {
            var host = LoadBundled();
            var mod = host.Find("mix-tracker");
            Assert.That(mod.Running, Is.True, mod.Error);
            ModMenuSection trackerSec = null, cheatSec = null;
            foreach (var s in mod.Sections)
            {
                if (s.Id == "mix-tracker") trackerSec = s;
                if (s.Id == "mix-tracker-cheat") cheatSec = s;
            }
            Assert.That(trackerSec, Is.Not.Null);
            Assert.That(cheatSec, Is.Not.Null);
            Assert.That(trackerSec.RequiresCheats, Is.False, "tracker section stays usable when cheats are off");
            Assert.That(cheatSec.RequiresCheats, Is.True, "cheat tier section carries cheats = true");

            // Verify ModActionsView folds and greys ONLY the cheat section while Locked (AllowCheatMods off).
            ModActionGroup BuildGroup(bool cheatsAllowed)
            {
                var g = new ModActionGroup { ModId = mod.Id, Name = mod.Name };
                foreach (var s in mod.Sections)
                    g.Sections.Add(new ModActionSection { Id = s.Id, Label = s.Label, Description = s.Description, Collapsed = s.Collapsed, Locked = s.RequiresCheats && !cheatsAllowed });
                foreach (var a in mod.Actions)
                {
                    var item = new ModAction { Id = a.Id, Label = a.Label, Description = a.Description, SectionId = a.SectionId };
                    foreach (var b in a.Buttons) item.Buttons.Add(new ModActionButton { Id = b.Id, Label = b.Label, Description = b.Description });
                    g.Actions.Add(item);
                }
                return g;
            }

            var go = new GameObject("MixTrackerCheatsSectionTest");
            try
            {
                var ui = go.AddComponent<Ui>();
                var parent = new VisualElement();
                ModActions.Set(new[] { BuildGroup(cheatsAllowed: false) });
                var view = new ModActionsView(parent, ui);
                view.Open();
                // Tracker section is expanded (header + 2 actions = 3 rows), cheat section is folded (1 header row, 0 child rows) = 4 rows total.
                Assert.That(view.RowCount, Is.EqualTo(4), "only the cheat section folds while cheats are off; tracker section stays expanded");
                Assert.That(view.IsSectionCollapsed("mix-tracker"), Is.False);
                Assert.That(view.IsSectionCollapsed("mix-tracker-cheat"), Is.True);
                var cheatHeader = parent.Q("mod-section-mix-tracker-cheat");
                var trackerHeader = parent.Q("mod-section-mix-tracker");
                Assert.That(trackerHeader, Is.Not.Null);
                Assert.That(cheatHeader, Is.Not.Null);
                Assert.That(trackerHeader.ClassListContains("pc-mod-section-locked"), Is.False);
                Assert.That(cheatHeader.ClassListContains("pc-mod-section-locked"), Is.True, "cheat section is greyed");

                ModActions.Set(new[] { BuildGroup(cheatsAllowed: true) });
                view.Open();
                // Now cheat section expands too (+1 button row = 5 rows) and is no longer greyed.
                Assert.That(view.RowCount, Is.EqualTo(5), "cheat section unfolds when Allow cheat mods is on");
                Assert.That(view.IsSectionCollapsed("mix-tracker-cheat"), Is.False);
                var cheatHeaderOn = parent.Q("mod-section-mix-tracker-cheat");
                Assert.That(cheatHeaderOn.ClassListContains("pc-mod-section-locked"), Is.False);
            }
            finally
            {
                ModActions.ResetForTest();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ---- 9. WindowDrag.Controller with real PointerId.mousePointerId (IPointerEvent), PointerCancel, and Dispose ----

        private sealed class TestMousePointer : IPointerEvent
        {
            public int pointerId { get; set; } = PointerId.mousePointerId;
            public string pointerType => UnityEngine.UIElements.PointerType.mouse;
            public bool isPrimary => true;
            public int button { get; set; }
            public int pressedButtons { get; set; }
            public Vector3 position { get; set; }
            public Vector3 localPosition { get; set; }
            public Vector3 deltaPosition => Vector3.zero;
            public float deltaTime => 0f;
            public int clickCount => 1;
            public float pressure => 0f;
            public float tangentialPressure => 0f;
            public float altitudeAngle => 0f;
            public float azimuthAngle => 0f;
            public float twist => 0f;
            public Vector2 tilt => Vector2.zero;
            public PenStatus penStatus => PenStatus.None;
            public Vector2 radius => Vector2.zero;
            public Vector2 radiusVariance => Vector2.zero;
            public EventModifiers modifiers => EventModifiers.None;
            public bool shiftKey => false;
            public bool ctrlKey => false;
            public bool commandKey => false;
            public bool altKey => false;
            public bool actionKey => false;
        }

        private static TestMousePointer MousePtr(Vector2 pos, int pressedButtons = 1) => new TestMousePointer
        {
            pointerId = PointerId.mousePointerId,
            button = 0,
            pressedButtons = pressedButtons,
            position = pos,
            localPosition = pos,
        };

        [Test]
        public void WindowDragControllerHandlesMousePointerIdCancelAndDisposeRelease()
        {
            using (var panel = new ModdingTests.ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var target = new VisualElement();
                target.style.position = Position.Absolute;
                target.style.left = 20;
                target.style.top = 20;
                target.style.width = 300;
                target.style.height = 200;
                var handle = new VisualElement();
                handle.style.width = 300;
                handle.style.height = 28;
                target.Add(handle);
                panel.Root.Add(target);
                panel.Layout();

                var moves = new List<Vector2>();
                var drops = new List<Vector2>();
                int clicks = 0;

                var ctrl = WindowDrag.Attach(
                    handle, target, () => panel.Root, () => true,
                    pos => { moves.Add(pos); WindowDrag.ApplyTopLeft(target, pos); },
                    pos => drops.Add(pos),
                    () => clicks++);

                // 1) Drag driven with PointerId.mousePointerId (IPointerEvent, not UnityEngine.Event)
                using (var down = PointerDownEvent.GetPooled(MousePtr(new Vector2(50, 30), pressedButtons: 1)))
                {
                    Assert.That(down.pointerId, Is.EqualTo(PointerId.mousePointerId));
                    down.target = handle;
                    handle.SendEvent(down);
                }
                Assert.That(handle.HasPointerCapture(PointerId.mousePointerId), Is.True, "mouse down captures PointerId.mousePointerId");
                Assert.That(ctrl.IsDragging, Is.False);

                using (var move = PointerMoveEvent.GetPooled(MousePtr(new Vector2(210, 140), pressedButtons: 1)))
                { move.target = handle; handle.SendEvent(move); }
                Assert.That(ctrl.IsDragging, Is.True);
                Assert.That(moves, Has.Count.EqualTo(1));

                using (var up = PointerUpEvent.GetPooled(MousePtr(new Vector2(210, 140), pressedButtons: 0)))
                { up.target = handle; handle.SendEvent(up); }
                Assert.That(ctrl.IsDragging, Is.False);
                Assert.That(handle.HasPointerCapture(PointerId.mousePointerId), Is.False, "mouse up releases capture");
                Assert.That(drops, Has.Count.EqualTo(1));
                Assert.That(clicks, Is.EqualTo(0));

                // 2) PointerCancelEvent before threshold cancels capture without firing onClick or onDrop
                using (var down = PointerDownEvent.GetPooled(MousePtr(new Vector2(210, 140), pressedButtons: 1)))
                { down.target = handle; handle.SendEvent(down); }
                Assert.That(handle.HasPointerCapture(PointerId.mousePointerId), Is.True);
                using (var cancel = PointerCancelEvent.GetPooled(MousePtr(new Vector2(211, 140), pressedButtons: 0)))
                { cancel.target = handle; handle.SendEvent(cancel); }
                Assert.That(handle.HasPointerCapture(PointerId.mousePointerId), Is.False, "PointerCancel releases mouse capture");
                Assert.That(ctrl.IsDragging, Is.False);
                Assert.That(clicks, Is.EqualTo(0), "PointerCancel does not trigger onClick");
                Assert.That(drops, Has.Count.EqualTo(1));

                // 3) PointerCancelEvent mid-drag ends drag, releases capture, and commits final position via onDrop
                using (var down = PointerDownEvent.GetPooled(MousePtr(new Vector2(210, 140), pressedButtons: 1)))
                { down.target = handle; handle.SendEvent(down); }
                using (var move = PointerMoveEvent.GetPooled(MousePtr(new Vector2(300, 200), pressedButtons: 1)))
                { move.target = handle; handle.SendEvent(move); }
                Assert.That(ctrl.IsDragging, Is.True);
                using (var cancel = PointerCancelEvent.GetPooled(MousePtr(new Vector2(300, 200), pressedButtons: 0)))
                { cancel.target = handle; handle.SendEvent(cancel); }
                Assert.That(ctrl.IsDragging, Is.False);
                Assert.That(handle.HasPointerCapture(PointerId.mousePointerId), Is.False);
                Assert.That(drops, Has.Count.EqualTo(2));

                // 4) Dispose() while holding PointerId.mousePointerId capture MUST release it!
                using (var down = PointerDownEvent.GetPooled(MousePtr(new Vector2(300, 200), pressedButtons: 1)))
                { down.target = handle; handle.SendEvent(down); }
                using (var move = PointerMoveEvent.GetPooled(MousePtr(new Vector2(360, 240), pressedButtons: 1)))
                { move.target = handle; handle.SendEvent(move); }
                Assert.That(handle.HasPointerCapture(PointerId.mousePointerId), Is.True, "capture held before Dispose");
                Assert.That(ctrl.IsDragging, Is.True);

                ctrl.Dispose();
                Assert.That(ctrl.IsDragging, Is.False, "Dispose ends active drag");
                Assert.That(handle.HasPointerCapture(PointerId.mousePointerId), Is.False,
                    "Dispose must release held PointerId.mousePointerId capture (even when mousePointerId <= 0)");
            }
        }

        // ---- 10. Full 64-Mix / 112-item cheat catalog switch stays within ModHost's 4 ms event budget ----

        [Test]
        public void Full64MixCatalogSwitchStaysWithinEventBudget()
        {
            const int itemCount = 112;
            var res = new ushort[itemCount * (itemCount + 1) / 2];
            int k = 0;
            for (int hi = 0; hi < itemCount; hi++)
            {
                int rowBase = hi * (hi + 1) / 2;
                for (int lo = 0; lo <= hi; lo++)
                {
                    res[rowBase + lo] = (ushort)(0x308b + (k++ % 64));
                }
            }
            _services.Table = new MixTableData(itemCount, res);
            for (int i = 0; i < 40; i++) _services.InvCounts[0x2000 + i] = 10 + i;
            _services.CheatsAllowedFlag = true;
            _state.Battle = true;
            _state.MixMenu = true;

            var host = LoadBundled();
            var mod = host.Find("mix-tracker");
            Assert.That(mod.Running, Is.True, mod.Error);

            // Exhaust WarmCalls so the tab switch runs under the strict 4 ms EventBudgetMs.
            for (int w = 0; w < 10; w++) host.Fire(ModEvent.MixChanged);

            var win = mod.OpenWindows[0];
            var modeTabs = FindItem(win, "mode-tabs");
            Assert.That(modeTabs, Is.Not.Null);
            host.ClickTab(win, win.Items.IndexOf(modeTabs), "all");
            TestContext.Out.WriteLine($"Full 64-Mix switch: steps={mod.BudgetSteps} (FreeSteps={ModBudget.FreeSteps})");
            Assert.That(mod.Running, Is.True, $"switching to full 64-Mix catalog must stay within 4 ms budget: {mod.Error}");
            Assert.That(mod.BudgetSteps, Is.LessThan(ModBudget.FreeSteps),
                "switching to full 64-Mix catalog must stay below FreeSteps so slow/busy boxes never trip the 4 ms budget");

            var allCards = FindItem(win, "mix-cards");
            Assert.That(allCards, Is.Not.Null);
            Assert.That(allCards.Cards, Has.Count.EqualTo(64), "all 64 Mixes rendered in cheat catalog");

            // Switching tier filter and clicking a card must also stay within budget.
            var tierTabs = FindItem(win, "tier-tabs");
            host.ClickTab(win, win.Items.IndexOf(tierTabs), "S");
            Assert.That(mod.Running, Is.True, mod.Error);
            var sCards = FindItem(win, "mix-cards");
            Assert.That(sCards.Cards.Count, Is.GreaterThanOrEqualTo(6));
            host.ClickCard(win, win.Items.IndexOf(sCards), 1);
            Assert.That(mod.Running, Is.True, mod.Error);
        }

        // ---- 11. Review Fix 2: large ulong inventory version + invalid IDs + read-only tables ----------------------

        [Test]
        public void LargeUlongInventoryVersionChangesStillRedrawWindow()
        {
            // Two distinct 64-bit FNV-1a-shaped versions above long.MaxValue (previously collided via Lua %d overflow).
            _services.InvVersion = 0xcbf29ce484222325UL;
            _services.InvCounts[0x2000] = 0;
            _state.Battle = true;
            _state.MixMenu = true;

            var host = LoadBundled();
            var mod = host.Find("mix-tracker");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.FireMixUsed(0x2000, 0x2000, 0x308b, 6, "P6", 10, 5.0);
            host.Fire(ModEvent.MixChanged);

            var win = mod.OpenWindows[0];
            var cards = FindItem(win, "mix-cards");
            Assert.That(cards, Is.Not.Null);
            Assert.That(cards.Cards[0].Muted, Is.True, "initially unavailable with count 0");

            // Inventory updates with another > long.MaxValue version: window MUST redraw to READY.
            _services.InvCounts[0x2000] = 4;
            _services.InvVersion = 0xd123456789abcdefUL;
            host.Fire(ModEvent.MixChanged);

            var cardsAfter = FindItem(win, "mix-cards");
            Assert.That(cardsAfter, Is.Not.Null);
            Assert.That(cardsAfter.Cards[0].Muted, Is.False, "window must redraw when large ulong version changes");
            Assert.That(cardsAfter.Cards[0].Mark, Is.EqualTo("READY"));
        }

        [Test]
        public void MixApiRejectsInvalidAndOutOfRangeIdsAndReturnsReadOnlyTables()
        {
            _services.CheatsAllowedFlag = true;
            _services.InvCounts[0x2000] = 3;
            _services.InvCounts[0x2003] = 3;
            string modDir = Path.Combine(_tempDir, "api28-bounds");
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "mod.toml"),
                "id = \"api28-bounds\"\nname = \"Api28Bounds\"\nversion = \"1.0\"\napi = 28\nenabled = true\ncheats = true\n");
            File.WriteAllText(Path.Combine(modDir, "main.lua"),
                "ffxu.log('in_nan=' .. ffxu.mix.item_name(0/0))\n" +
                "ffxu.log('in_inf=' .. ffxu.mix.item_name(math.huge))\n" +
                "ffxu.log('in_neg=' .. ffxu.mix.item_name(-1))\n" +
                "ffxu.log('in_big=' .. ffxu.mix.item_name(0x10000))\n" +
                "ffxu.log('in_badhi=' .. ffxu.mix.item_name(0x308b))\n" +
                "ffxu.log('cn_nan=' .. ffxu.mix.command_name(0/0))\n" +
                "ffxu.log('cn_neg=' .. ffxu.mix.command_name(-5))\n" +
                "ffxu.log('cn_big=' .. ffxu.mix.command_name(0x10000))\n" +
                "ffxu.log('pf_nan=' .. #ffxu.mix.pairs_for(0/0))\n" +
                "ffxu.log('pf_neg=' .. #ffxu.mix.pairs_for(-1))\n" +
                "ffxu.log('pf_big=' .. #ffxu.mix.pairs_for(0x10000))\n" +
                "local cat = ffxu.mix.catalog()\n" +
                "ffxu.log('cat_ro=' .. tostring(pcall(function() cat[1].name = 'x' end)))\n" +
                "local pf = ffxu.mix.pairs_for(0x30c6)\n" +
                "ffxu.log('pf_ro=' .. tostring(pcall(function() pf[1].a = 1 end)))\n");

            var host = new ModHost(_services, _state);
            host.LoadAll(_tempDir);
            var m = host.Find("api28-bounds");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(_services.Logs, Does.Contain("api28-bounds:in_nan="));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:in_inf="));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:in_neg="));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:in_big="));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:in_badhi="));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:cn_nan="));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:cn_neg="));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:cn_big="));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:pf_nan=0"));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:pf_neg=0"));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:pf_big=0"));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:cat_ro=false"));
            Assert.That(_services.Logs, Does.Contain("api28-bounds:pf_ro=false"));
            Assert.That(_services.ResolvedItemIds.FindAll(id => id < 0 || id > 0x20ff), Is.Empty,
                "invalid item IDs must never reach ResolveMixItemName");
            Assert.That(_services.ResolvedCommandIds.FindAll(id => id < 0 || id > 0xffff), Is.Empty,
                "invalid command IDs must never reach ResolveMixCommandName");
            Assert.That(ModRuntime.NormalizeMixSeq(0, 3), Is.EqualTo(0u), "native seq reset to 0 resets lastMixSeq");
            Assert.That(ModRuntime.NormalizeMixSeq(1, 3), Is.EqualTo(0u), "native seq smaller than lastMixSeq resets");
            Assert.That(ModRuntime.NormalizeMixSeq(5, 3), Is.EqualTo(3u), "monotonic native seq preserves lastMixSeq");
        }

        // ---- 12. Review Fix 3: WindowDrag percent-to-pixel, post-layout reclamp, hide-mid-drag capture release -----

        [Test]
        public void ApplyTopLeftReplacesPercentUnitsEvenWhenNumericValueMatches()
        {
            var e = new VisualElement();
            e.style.left = Length.Percent(50f);
            e.style.top = Length.Percent(50f);
            WindowDrag.ApplyTopLeft(e, new Vector2(50f, 50f));
            Assert.That(e.style.left.value.unit, Is.EqualTo(LengthUnit.Pixel), "percent left must switch to pixels");
            Assert.That(e.style.left.value.value, Is.EqualTo(50f));
            Assert.That(e.style.top.value.unit, Is.EqualTo(LengthUnit.Pixel), "percent top must switch to pixels");
            Assert.That(e.style.top.value.value, Is.EqualTo(50f));
        }

        [Test]
        public void RestoredDragPosReclampsAfterFirstLayoutAndWindowGrowth()
        {
            _services.InvCounts[0x2000] = 4;
            _services.InvCounts[0x2002] = 4;
            _state.Battle = true;
            _state.MixMenu = true;

            // Record a Mix and save a near-bottom position via WindowMoved + store round-trip.
            var host0 = LoadBundled();
            host0.FireMixUsed(0x2002, 0x2002, 0x3090, 6, "P6", 10, 5.0);
            host0.Fire(ModEvent.MixChanged);
            host0.WindowMoved(host0.Find("mix-tracker").OpenWindows[0], 700f, 680f);
            host0.UnloadAll();

            var host = LoadBundled();
            host.Fire(ModEvent.MixChanged);
            var win = host.Find("mix-tracker").OpenWindows[0];
            Assert.That(win.HasDragPos, Is.True, "saved near-bottom drag position loaded from store");

            using (var panel = new ModdingTests.ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                panel.Layout();
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();

                // Frame 1: window created & laid out (root.layout.height was 0 during Layout()).
                views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();
                // Frame 2: Yoga has now computed root.layout.height; ClampDraggedOrHeight must re-clamp!
                views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: 1.016, paused: false);

                var root = views.RootOfForTest(win);
                Assert.That(root.layout.height, Is.GreaterThan(40f), "window must have laid-out height");
                Assert.That(win.DragY + root.layout.height, Is.LessThanOrEqualTo(720f - WindowDrag.DefaultMargin + 1f),
                    $"restored drag position ({win.DragY:F1} + {root.layout.height:F1}) must re-clamp inside 720px viewport after layout");
            }
        }

        [Test]
        public void HidingDraggableWindowMidDragReleasesPointerCapture()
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
                panel.Layout();
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();

                var root = views.RootOfForTest(win);
                var title = root[0] as Label;
                Assert.That(title, Is.Not.Null);

                using (var down = PointerDownEvent.GetPooled(MousePtr(new Vector2(600, 30), pressedButtons: 1)))
                { down.target = title; title.SendEvent(down); }
                using (var move = PointerMoveEvent.GetPooled(MousePtr(new Vector2(680, 90), pressedButtons: 1)))
                { move.target = title; title.SendEvent(move); }
                Assert.That(title.HasPointerCapture(PointerId.mousePointerId), Is.True, "capture held mid-drag");
                Assert.That(views.PointerOverForTest, Is.True, "PointerOver stays true while dragging");

                // Hide the window while the user is mid-drag (e.g. Esc menu or battle end).
                views.TickAnchored(snap, hidden: true, battle: true, gameMenu: false, now: 1.016, paused: false);
                Assert.That(title.HasPointerCapture(PointerId.mousePointerId), Is.False,
                    "hiding a draggable window mid-drag must release pointer capture");
                Assert.That(views.PointerOverForTest, Is.False, "PointerOver clears when hidden mid-drag");
            }
        }

        // ---- 13. Review Fix 4: Default Mix Tracker placement clears CTB active-turn name callout and Mix menu ------

        [Test]
        public void DefaultPlacementClearsCtbBarNameCalloutAndMixCommandMenuAt1280()
        {
            _state.Battle = true;
            _state.MixMenu = true;
            var host = LoadBundled();
            host.Fire(ModEvent.MixChanged);
            var win = host.Find("mix-tracker").OpenWindows[0];

            Assert.That(win.Anchor, Is.EqualTo(ModAnchor.TopRight));
            Assert.That(win.HasDragPos, Is.False);
            // ModWindows top_right uses 16px margin: right edge in 1280px safe area is (1280 - 16 + win.X).
            // CTB bar RowWidth (174) + name gap (8) + active-turn name callout (~110) + right inset (16) = 308px.
            float rightEdge = 1280f - 16f + win.X;
            float leftEdge = rightEdge - win.Width;
            Assert.That(rightEdge, Is.LessThanOrEqualTo(1280f - 308f),
                $"default right edge {rightEdge:F0} overlaps CTB active-turn name callout (must be <= 972 at 1280w)");
            Assert.That(leftEdge, Is.GreaterThanOrEqualTo(520f),
                $"default left edge {leftEdge:F0} overlaps Mix command list (must be >= 520 at 1280w)");
        }
    }
}
