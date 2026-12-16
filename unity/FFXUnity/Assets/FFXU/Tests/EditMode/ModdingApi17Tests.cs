// FFXU (lane B355, airship-unlocks): mod API 17 tests — read-only airship destination state (ffxu.airship),
// cheat-gated unlocks (ffxu.cheats.unlock_airship), password-screen window visibility (show = "password",
// ffxu.state.password_entry), API 16 isolation, text extraction, and the bundled airship-helper mod.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private sealed class AirshipCheatServices : Services, IModCheats, IModAirship, IModAirshipCheats
        {
            public bool Allowed;
            public string Refusal;
            public int Mask = 0;
            public readonly Dictionary<int, string> Names = new Dictionary<int, string>
            {
                { 0, "Place Alpha" },
                { 2, "Place Beta" },
                { 7, "Place Gamma" },
                { 8, "Place Delta" },
                { 9, "Place Epsilon" },
                { 10, "Place Zeta" },
                { 5, "Place Pw1" },
                { 4, "Place Pw2 #1" },
                { 6, "Place Pw3 #2" },
            };
            public readonly Dictionary<int, string> Passwords = new Dictionary<int, string>
            {
                { 1, "CODEONE" },
                { 2, "CODETWO" },
                { 3, "CODETHREE" },
            };
            public readonly List<uint> AirshipUnlocks = new List<uint>();
            public readonly Dictionary<long, string> Answers = new Dictionary<long, string>();
            private long _nextTicket = 1;

            public bool CheatsAllowed => Allowed;

            public long GrantAp(uint mask, uint amount, out string error)
            {
                error = "unused";
                return 0;
            }

            public int GrantApResult(long ticket, out string json)
            {
                json = "";
                return -1;
            }

            public IReadOnlyList<ModMember> Members() => Array.Empty<ModMember>();

            public int AirshipDestinationsMask() => Mask;

            public string AirshipDestinationName(int bit) => Names.TryGetValue(bit, out string name) ? name : "";

            public string AirshipPassword(int passwordNum) => Passwords.TryGetValue(passwordNum, out string pw) ? pw : "";

            public long UnlockAirshipDestinations(uint mask, out string error)
            {
                error = Refusal ?? "";
                if (Refusal != null) return 0;
                AirshipUnlocks.Add(mask);
                return _nextTicket++;
            }

            public int UnlockAirshipDestinationsResult(long ticket, out string json)
            {
                if (Answers.TryGetValue(ticket, out json)) { Answers.Remove(ticket); return json == null ? -1 : 1; }
                json = "";
                return 0;
            }
        }

        private static string Api17Toml(string id, bool cheats) => Toml(id, 17, cheats ? "cheats = true\n" : "");

        // ---- API 16 isolation --------------------------------------------------------------------------------------

        [Test]
        public void Api16ModsDoNotSeeApi17AirshipOrPasswordShow()
        {
            Write("api16-iso",
                "ffxu.log('air:' .. tostring(ffxu.airship) .. ':unlock:' .. tostring(ffxu.cheats.unlock_airship) .. ':pw:' .. tostring(ffxu.state.password_entry))\n" +
                "local ok = pcall(function() ffxu.ui.window('w', { show = 'password', items = {} }) end)\n" +
                "local ok_ev = pcall(function() ffxu.on('airship_changed', function() end) end)\n" +
                "ffxu.log('pwshow:' .. tostring(ok) .. ':ev:' .. tostring(ok_ev))",
                Toml("api16-iso", 16, "cheats = true\n"));
            var host = Load();
            Assert.That(host.Find("api16-iso").Running, Is.True, host.Find("api16-iso").Error);
            var logs = _services.Logs("api16-iso");
            Assert.That(logs, Does.Contain("air:nil:unlock:nil:pw:nil"));
            Assert.That(logs, Does.Contain("pwshow:false:ev:false"), "API 16 mods must not accept show = 'password' or airship_changed");
        }

        // ---- Read-only ffxu.airship.destinations (no cheat gate) ---------------------------------------------------

        [Test]
        public void Api17AirshipDestinationsReadsLiveStateWithoutCheatGate()
        {
            var svc = new AirshipCheatServices { Allowed = false, Mask = (1 << 2) | (1 << 5) };
            _services = svc;
            Write("reader", @"
local list, err = ffxu.airship.destinations()
ffxu.log('count:' .. tostring(#list) .. ':err:' .. tostring(err))
local found_ids = {}
local search_count, pw_count = 0, 0
for i, d in ipairs(list) do
  if d.found then found_ids[#found_ids + 1] = d.id .. ':' .. d.name end
  if d.method == 'search' then
    search_count = search_count + 1
    assert(type(d.x) == 'number' and type(d.y) == 'number', 'search entry needs x/y')
    assert(d.password_num == nil and d.password == nil, 'search entry has no password')
  elseif d.method == 'password' then
    pw_count = pw_count + 1
    assert(type(d.password_num) == 'number' and type(d.password) == 'string', 'password entry needs num/pw')
    assert(d.x == nil and d.y == nil, 'password entry has no x/y')
  end
end
ffxu.log('kinds:' .. search_count .. ':' .. pw_count)
ffxu.log('found:' .. table.concat(found_ids, ','))
local ro = pcall(function() list[1].found = true end)
ffxu.log('ro:' .. tostring(ro))
", Api17Toml("reader", false));
            var host = Load();
            var m = host.Find("reader");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = svc.Logs("reader");
            Assert.That(logs, Does.Contain("count:9:err:nil"));
            Assert.That(logs, Does.Contain("kinds:6:3"));
            Assert.That(logs, Does.Contain("found:search_2:Place Beta,password_1:Place Pw1"));
            Assert.That(logs, Does.Contain("ro:false"), "destination entries must be read-only");
        }

        [Test]
        public void Api17AirshipDestinationsReturnsNilWhenNoGameLoaded()
        {
            var svc = new AirshipCheatServices { Mask = -1 };
            _services = svc;
            Write("nogame", @"
local list, err = ffxu.airship.destinations()
ffxu.log('res:' .. tostring(list) .. ':' .. tostring(err))
", Api17Toml("nogame", false));
            var host = Load();
            Assert.That(host.Find("nogame").Running, Is.True, host.Find("nogame").Error);
            Assert.That(svc.Logs("nogame"), Does.Contain("res:nil:no game is loaded"));
        }

        // ---- Cheat-gated ffxu.cheats.unlock_airship ----------------------------------------------------------------

        [Test]
        public void Api17UnlockAirshipEnforcesCheatGatesAndLogsOneToastPerGrant()
        {
            var svc = new AirshipCheatServices { Allowed = false };
            _services = svc;
            Write("no-manifest", @"
local ok, why = ffxu.cheats.unlock_airship('all')
ffxu.log('noman:' .. tostring(ok) .. ':' .. tostring(why))
", Api17Toml("no-manifest", false));
            Write("cheater", @"
ffxu.menu.action('one', 'One', function()
  local ok, why = ffxu.cheats.unlock_airship('search_2', function(r)
    ffxu.log('cb1:' .. tostring(r.ok) .. ':' .. tostring(r.added_count) .. ':' .. tostring(r.already_count))
  end)
  ffxu.log('one:' .. tostring(ok) .. ':' .. tostring(why))
end)
ffxu.menu.action('all', 'All', function()
  local ok, why = ffxu.cheats.unlock_airship('all', function(r)
    ffxu.log('cball:' .. tostring(r.ok) .. ':' .. tostring(r.added_count) .. ':' .. tostring(r.mask_after))
  end)
  ffxu.log('all:' .. tostring(ok) .. ':' .. tostring(why))
end)
ffxu.menu.action('batch', 'Batch', function()
  local ok, why = ffxu.cheats.unlock_airship({ 0, 'password_1' })
  ffxu.log('batch:' .. tostring(ok) .. ':' .. tostring(why))
end)
ffxu.menu.action('bad', 'Bad', function()
  local ok = pcall(function() ffxu.cheats.unlock_airship(1) end) -- Sin bit 1 is not discoverable
  local ok2 = pcall(function() ffxu.cheats.unlock_airship('bogus') end)
  ffxu.log('bad:' .. tostring(ok) .. ':' .. tostring(ok2))
end)
", Api17Toml("cheater", true));

            var host = Load();
            Assert.That(host.Find("no-manifest").Running, Is.True, host.Find("no-manifest").Error);
            Assert.That(host.Find("cheater").Running, Is.True, host.Find("cheater").Error);
            Assert.That(svc.Logs("no-manifest"), Has.Some.Contains("noman:false:"));
            Assert.That(svc.AirshipUnlocks, Is.Empty);

            // Allow cheat mods OFF -> refused with one toast, nothing sent
            int toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "one"), Is.Null);
            Assert.That(svc.AirshipUnlocks, Is.Empty);
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1), "exactly one refusal toast");
            Assert.That(svc.Logs("cheater"), Has.Some.Contains("one:false:"));

            // Turn Allow cheat mods ON
            svc.Allowed = true;
            Assert.That(host.RunAction("cheater", "bad"), Is.Null);
            Assert.That(svc.Logs("cheater"), Does.Contain("bad:false:false"));

            // Single unlock -> ticket 1 -> 1 toast on answer
            toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "one"), Is.Null);
            Assert.That(svc.AirshipUnlocks, Is.EqualTo(new uint[] { 1u << 2 }));
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(0), "toast waits for game-thread answer");
            svc.Answers[1] = "{\"ok\":true,\"mask_asked\":4,\"mask_before\":0,\"mask_after\":4,\"added\":4,\"already\":0}";
            host.PollCheats();
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1), "exactly one toast per grant");
            Assert.That(svc.Logs("cheater"), Does.Contain("cb1:true:1:0"));
            Assert.That(svc.Logs("cheater"), Has.Some.Contains("Place Beta"));

            // Unlock all -> ticket 2 (0x07f5)
            toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "all"), Is.Null);
            Assert.That(svc.AirshipUnlocks[1], Is.EqualTo(0x07f5u));
            svc.Answers[2] = "{\"ok\":true,\"mask_asked\":2037,\"mask_before\":4,\"mask_after\":2037,\"added\":2033,\"already\":4}";
            host.PollCheats();
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1), "one toast for unlock all");
            Assert.That(svc.Logs("cheater"), Does.Contain("cball:true:8:2037"));

            // Batch unlock -> ticket 3 -> native refusal (e.g. battle) logs one toast
            toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "batch"), Is.Null);
            Assert.That(svc.AirshipUnlocks[2], Is.EqualTo((1u << 0) | (1u << 5)));
            svc.Answers[3] = "{\"ok\":false,\"error\":\"not in battle\"}";
            host.PollCheats();
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1), "one toast on native refusal");
            Assert.That(svc.Calls, Has.Some.Contains("refused: not in battle"));
        }

        // ---- Localized text extraction & window visibility ---------------------------------------------------------

        [Test]
        public void Api17ExtractLocatedNameHandlesHighlightedAndPlainText()
        {
            Assert.That(
                AirshipDestinationText.ExtractLocatedName("{09:30}Located {0a:43}Sample Place{0a:41}!\nAdded to list!"),
                Is.EqualTo("Sample Place"));
            Assert.That(
                AirshipDestinationText.ExtractLocatedName("{09:30}Plain Place!"),
                Is.EqualTo("Plain Place"));
            Assert.That(
                AirshipDestinationText.ExtractLocatedName("{09:30}¡Alpha Beta!\nSecond line"),
                Is.EqualTo("Alpha Beta"));
            Assert.That(
                AirshipDestinationText.ExtractLocatedName(null),
                Is.EqualTo(""));
        }

        [Test]
        public void Api17WindowVisibilityShowsPasswordWindowsOnlyOnAirshipPasswordScreen()
        {
            // Normal field window: visible in field, hidden during any NameEntry
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Field, false, false, false, false, false), Is.True);
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Field, false, true, false, false, false), Is.False);
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Field, false, true, true, false, false), Is.False);

            // Field + Password window: visible in field AND airship password screen, hidden on character rename and Esc
            var show = ModShow.Field | ModShow.Password;
            Assert.That(ModWindowVisibility.ShouldShow(show, false, false, false, false, false), Is.True);
            Assert.That(ModWindowVisibility.ShouldShow(show, false, true, true, false, false), Is.True,
                "airship password screen shows windows with ModShow.Password");
            Assert.That(ModWindowVisibility.ShouldShow(show, false, true, false, false, false), Is.False,
                "character/aeon rename NameEntry must NOT show ModShow.Password windows");
            Assert.That(ModWindowVisibility.ShouldShow(show, true, true, true, false, false), Is.False,
                "Esc menu / movie / save screen still hides password windows");
            Assert.That(ModWindowVisibility.ShouldShow(show, false, false, false, true, false), Is.False,
                "not shown in battle without ModShow.Battle");
        }

        [Test]
        public void Api17PasswordOverlayStaysAboveNameEntryAndBelowEscMenu()
        {
            var root = new VisualElement();
            var safe = new VisualElement { name = "safe-area" };
            var nameEntry = new VisualElement { name = "name-entry-layer" };
            var menu = UiOrder.MarkFront(new VisualElement { name = "pause-layer" });
            var saves = UiOrder.MarkFront(new VisualElement { name = "saves-layer" });
            var toast = UiOrder.MarkFront(new VisualElement { name = "save-notice-safe" });
            root.Add(safe);
            root.Add(nameEntry);
            root.Add(menu);
            root.Add(saves);
            root.Add(toast);

            var overPassword = new VisualElement { name = "mod-windows-password" };
            root.Add(overPassword);
            UiOrder.PlaceUnderFront(overPassword);
            Assert.That(root.IndexOf(overPassword), Is.GreaterThan(root.IndexOf(nameEntry)));

            // Ui.LateUpdate runs PlaceUnderFront + Settle on NameEntry.Layer every frame while NameEntry.Open is true
            UiOrder.PlaceUnderFront(nameEntry);
            UiOrder.Settle(nameEntry);
            Assert.That(root.IndexOf(overPassword), Is.GreaterThan(root.IndexOf(nameEntry)),
                "mod-windows-password must stay above name-entry-layer so helper windows are undimmed and clickable");
            Assert.That(root.IndexOf(overPassword), Is.LessThan(root.IndexOf(menu)),
                "mod-windows-password must stay below the Esc menu");
            Assert.That(root.IndexOf(overPassword), Is.LessThan(root.IndexOf(toast)),
                "mod-windows-password must stay below toasts");
            Assert.That(UiOrder.Settle(nameEntry), Is.EqualTo(0), "no per-frame ping-pong");

            // Esc menu settling over name entry keeps both name-entry-layer and mod-windows-password under the menu
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(0));
            Assert.That(root.IndexOf(overPassword), Is.GreaterThan(root.IndexOf(nameEntry)));
            Assert.That(root.IndexOf(overPassword), Is.LessThan(root.IndexOf(menu)));
        }

        // ---- Bundled airship-helper mod ----------------------------------------------------------------------------

        [Test]
        public void Api17BundledAirshipHelperWindowVisibilityGatingAndUnlocks()
        {
            var svc = new AirshipCheatServices { Allowed = false, Mask = 1 << 0 };
            _services = svc;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            string tomlPath = Path.Combine(bundledDir, "airship-helper", "mod.toml");
            Assert.That(File.Exists(tomlPath), Is.True, "bundled airship-helper/mod.toml must exist");
            var manifest = ModManifest.Parse(File.ReadAllText(tomlPath), "airship-helper", out string parseErr);
            Assert.That(manifest, Is.Not.Null, parseErr);
            Assert.That(manifest.Api, Is.EqualTo(24), "the helper folds its window, so it asks for mod API 24");
            Assert.That(manifest.Enabled, Is.True, "the bundled helper is on from the start (mod.toml enabled = true); its readout needs no cheat");
            Assert.That(manifest.Cheats, Is.True);

            _state.Map = 66;
            _state.PasswordEntry = false;
            var host = new ModHost(_services, _state, id => id == "airship-helper" ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            var mod = host.Find("airship-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            // lane B460: this walk unlocks all 9 and then opens the password screen; with "Hide when all destinations are
            // found" on, that new visit would start shut (AirshipHelperHideTests), so it runs with the setting off
            Assert.That(host.SetModSettingIndex("airship-helper", "hide_when_all_found", 0), Is.True);

            // Normal field room: window is NOT open
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Is.Empty, "window stays closed outside airship NavMap and password screen");

            // Enter airship NavMap (map 382): window opens with Field | Password show flags and 9 list entries
            _state.Map = 382;
            host.Fire(ModEvent.MapLoaded, 382, "Airship - Bridge");
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var win = mod.OpenWindows[0];
            Assert.That(win.Show.HasFlag(ModShow.Field), Is.True);
            Assert.That(win.Show.HasFlag(ModShow.Password), Is.True);

            int listIdx = FindItemIndex(win, ModItemKind.List);
            Assert.That(listIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(win.Items[listIdx].Rows, Has.Count.EqualTo(9));
            Assert.That(win.Items[listIdx].Rows[0], Does.Contain("[✓]").And.Contain("Place Alpha").And.Contain("14").And.Contain("60"));
            Assert.That(win.Items[listIdx].Rows[1], Does.Contain("[ ]").And.Contain("Place Beta").And.Contain("72").And.Contain("36"));
            Assert.That(win.Items[listIdx].Rows[6], Does.Contain("Place Pw1").And.Contain("Pw #1"));
            Assert.That(win.Items[listIdx].Rows[6], Does.Not.Contain("CODEONE"), "passwords hidden by default");

            // Select row 2 (Place Beta, bit 2) and click Unlock while AllowCheatMods is OFF -> refused, 1 toast, 0 native calls
            host.Click(win, listIdx, 2);
            int unlockOneIdx = FindButtonIndex(win, "Unlock:");
            Assert.That(unlockOneIdx, Is.GreaterThanOrEqualTo(0));
            int toasts = CountToasts(svc, "airship-helper");
            host.Click(win, unlockOneIdx);
            Assert.That(svc.AirshipUnlocks, Is.Empty);
            Assert.That(CountToasts(svc, "airship-helper") - toasts, Is.EqualTo(1));

            // Turn AllowCheatMods ON -> Unlock selected sends bit 2; Unlock all sends 0x07f5
            svc.Allowed = true;
            host.Click(win, unlockOneIdx);
            Assert.That(svc.AirshipUnlocks, Is.EqualTo(new uint[] { 1u << 2 }));
            svc.Mask |= 1 << 2;
            svc.Answers[1] = "{\"ok\":true,\"mask_asked\":4,\"mask_before\":1,\"mask_after\":5,\"added\":4,\"already\":0}";
            toasts = CountToasts(svc, "airship-helper");
            host.PollCheats();
            Assert.That(CountToasts(svc, "airship-helper") - toasts, Is.EqualTo(1));

            int unlockAllIdx = FindButtonIndex(win, "Unlock all");
            Assert.That(unlockAllIdx, Is.GreaterThanOrEqualTo(0));
            host.Click(win, unlockAllIdx);
            Assert.That(svc.AirshipUnlocks[1], Is.EqualTo(0x07f5u));
            svc.Mask = 0x07f5;
            svc.Answers[2] = "{\"ok\":true,\"mask_asked\":2037,\"mask_before\":5,\"mask_after\":2037,\"added\":2032,\"already\":5}";
            toasts = CountToasts(svc, "airship-helper");
            host.PollCheats();
            Assert.That(CountToasts(svc, "airship-helper") - toasts, Is.EqualTo(1));

            // Toggle "Show passwords" -> reveals runtime password without hardcoding
            int pwBtnIdx = FindButtonIndex(win, "Show passwords");
            Assert.That(pwBtnIdx, Is.GreaterThanOrEqualTo(0));
            host.Click(win, pwBtnIdx);
            Assert.That(win.Items[listIdx].Rows[6], Does.Contain("CODEONE"));

            // Leave map 382 to bridge map 194 -> window closes
            _state.Map = 194;
            host.Fire(ModEvent.MapLoaded, 194, "Airship - Bridge");
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Is.Empty, "window closes after leaving map 382");

            // Password screen opens -> compact 3-row password view opens beside dialog with passwords visible
            _state.PasswordEntry = true;
            host.Fire(ModEvent.AirshipChanged);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var pwWin = mod.OpenWindows[0];
            Assert.That(pwWin.Title, Does.Contain("Passwords (3/3)"));
            int pwListIdx = FindItemIndex(pwWin, ModItemKind.List);
            Assert.That(pwWin.Items[pwListIdx].Rows, Has.Count.EqualTo(3));
            Assert.That(pwWin.Items[pwListIdx].Rows[0], Does.Contain("CODEONE"));
            _state.PasswordEntry = false;
            host.Fire(ModEvent.AirshipChanged);
            Assert.That(mod.OpenWindows, Is.Empty);

            // Esc › Mods toggle opens window in any field room, and closes it on second toggle
            Assert.That(host.RunAction("airship-helper", "toggle-window"), Is.Null);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            Assert.That(host.RunAction("airship-helper", "toggle-window"), Is.Null);
            Assert.That(mod.OpenWindows, Is.Empty);

            // In battle: Esc › Mods unlock refuses synchronously without queuing native unlock
            _state.Battle = true;
            int beforeBattle = svc.AirshipUnlocks.Count;
            toasts = CountToasts(svc, "airship-helper");
            Assert.That(host.RunAction("airship-helper", "unlock-all"), Is.Null);
            Assert.That(svc.AirshipUnlocks.Count, Is.EqualTo(beforeBattle));
            Assert.That(CountToasts(svc, "airship-helper") - toasts, Is.EqualTo(1));
        }

        [Test]
        public void Api17BundledAirshipHelperRunsWithoutASavedChoice()
        {
            var svc = new AirshipCheatServices { Allowed = false, Mask = 1 << 0 };
            _services = svc;
            _state.Map = 66;
            _state.PasswordEntry = false;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            // No saved on/off choice: a player who never opened Settings › Mods
            var host = new ModHost(_services, _state, _ => null);
            host.LoadAll(_dir, bundledDir);
            var mod = host.Find("airship-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, "the bundled helper is on from the start: " + mod.Error);
        }

        [Test]
        public void Api17BundledAirshipHelperStaysOffWhenThePlayerSwitchedItOff()
        {
            var svc = new AirshipCheatServices { Allowed = false, Mask = 1 << 0 };
            _services = svc;
            _state.Map = 66;
            _state.PasswordEntry = false;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            var host = new ModHost(_services, _state, id => id == "airship-helper" ? false : (bool?)null);
            host.LoadAll(_dir, bundledDir);
            var mod = host.Find("airship-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.False, "a saved Off wins over the mod's default");
        }

        [Test]
        public void Api17BundledAirshipHelperHidesPasswordsByDefaultUntilSwitchedOn()
        {
            var svc = new AirshipCheatServices { Allowed = false, Mask = 1 << 0 };
            _services = svc;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            _state.Map = 382;
            _state.PasswordEntry = false;
            var host = new ModHost(_services, _state, _ => null);
            host.LoadAll(_dir, bundledDir);
            var mod = host.Find("airship-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.MapLoaded, 382, "Airship - Bridge");
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var win = mod.OpenWindows[0];

            // A fresh player: Settings › Mods says Off, the window names no password, and says how to show them
            int listIdx = FindItemIndex(win, ModItemKind.List);
            int hintIdx = FindItemIndex(win, ModItemKind.Text);
            host.Click(win, listIdx, 7); // the first Password destination (not found)
            Assert.That(host.GetModSettingIndex("airship-helper", "show_passwords"), Is.EqualTo(0));
            Assert.That(host.FormatModSetting("airship-helper", "show_passwords"), Is.EqualTo("Off"));
            Assert.That(win.Items[listIdx].Rows[6], Does.Contain("Pw #1").And.Not.Contain("CODEONE"));
            Assert.That(win.Items[hintIdx].Text, Does.Contain("click Show passwords").And.Not.Contain("CODEONE"));
            Assert.That(FindButtonIndex(win, "Show passwords"), Is.GreaterThanOrEqualTo(0), "the window keeps its Show passwords button");

            // The same on the airship password screen
            _state.PasswordEntry = true;
            host.Fire(ModEvent.AirshipChanged);
            var pwWin = mod.OpenWindows[0];
            int pwListIdx = FindItemIndex(pwWin, ModItemKind.List);
            Assert.That(pwWin.Items[pwListIdx].Rows[0], Does.Contain("Password #1").And.Not.Contain("CODEONE"));
            _state.PasswordEntry = false;
            host.Fire(ModEvent.AirshipChanged);
            win = mod.OpenWindows[0];
            listIdx = FindItemIndex(win, ModItemKind.List);
            hintIdx = FindItemIndex(win, ModItemKind.Text);

            // Switching it on (Settings › Mods "On") shows them, and the button then offers to hide them
            Assert.That(host.SetModSettingIndex("airship-helper", "show_passwords", 1), Is.True);
            Assert.That(win.Items[listIdx].Rows[6], Does.Contain("CODEONE"));
            Assert.That(win.Items[hintIdx].Text, Does.Contain("CODEONE"));
            Assert.That(host.GetModSettingIndex("airship-helper", "show_passwords"), Is.EqualTo(1));
            Assert.That(host.FormatModSetting("airship-helper", "show_passwords"), Is.EqualTo("On"));
            Assert.That(FindButtonIndex(win, "Hide passwords"), Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void Api17AirshipHelperAllocatesNothingInIdleUpdate()
        {
            var svc = new AirshipCheatServices { Allowed = false, Mask = 1 << 0 };
            _services = svc;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            _state.Map = 382;
            _state.PasswordEntry = false;
            var host = new ModHost(_services, _state, id => id == "airship-helper" ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            var mod = host.Find("airship-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.MapLoaded, 382, "Airship - Bridge");
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));

            for (int i = 0; i < 10; i++) host.Fire(ModEvent.Update);
            Assert.That(Allocations.Least(() => host.Fire(ModEvent.Update)), Is.EqualTo(0),
                "idle update on the NavMap with the helper open must not allocate per frame");

            // Also verify zero allocation on idle update when closed in a field room
            _state.Map = 66;
            host.Fire(ModEvent.MapLoaded, 66, "Calm Lands");
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Is.Empty);
            Assert.That(Allocations.Least(() => host.Fire(ModEvent.Update)), Is.EqualTo(0),
                "idle update outside the NavMap must not allocate per frame");
        }

        [Test]
        public void Api17AirshipDestinationsCachesReadOnlyTableUntilStateChanges()
        {
            var svc = new AirshipCheatServices { Allowed = false, Mask = 1 << 2 };
            _services = svc;
            Write("airship-cache", @"
local a = ffxu.airship.destinations()
local b = ffxu.airship.destinations()
ffxu.log('same:' .. tostring(a == b))
local ok_top = pcall(function() ffxu.airship.destinations = nil end)
local ok_arr = pcall(function() a[1] = nil end)
local ok_ins = pcall(function() table.insert(a, {}) end)
local ok_row = pcall(function() a[1].found = true end)
ffxu.log('ro:' .. tostring(ok_top) .. ':' .. tostring(ok_arr) .. ':' .. tostring(ok_ins) .. ':' .. tostring(ok_row))
ffxu.on('update', function()
  local cur = ffxu.airship.destinations()
  if cur ~= a then
    a = cur
    ffxu.log('changed:' .. tostring(cur[1].found) .. ':' .. cur[1].name)
  end
end)
", Api17Toml("airship-cache", false));
            var host = Load();
            var m = host.Find("airship-cache");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = svc.Logs("airship-cache");
            Assert.That(logs, Does.Contain("same:true"), "repeated calls with unchanged state reuse the cached read-only table");
            Assert.That(logs, Does.Contain("ro:false:false:false:false"), "ffxu.airship, destinations list, and entries are read-only");

            svc.Mask |= 1 << 0;
            host.Fire(ModEvent.Update);
            Assert.That(svc.Logs("airship-cache"), Does.Contain("changed:true:Place Alpha"));

            svc.Names[0] = "Renamed Place";
            host.Fire(ModEvent.Update);
            Assert.That(svc.Logs("airship-cache"), Does.Contain("changed:true:Renamed Place"));
        }

        private static int CountToasts(Services svc, string modId)
        {
            string prefix = "toast " + modId + ":";
            int n = 0;
            foreach (var c in svc.Calls) if (c.StartsWith(prefix, StringComparison.Ordinal)) n++;
            return n;
        }

        private static int FindItemIndex(ModWindow w, ModItemKind kind)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Kind == kind) return i;
            return -1;
        }

        private static int FindItemById(ModWindow w, string id)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id == id) return i;
            return -1;
        }

        private static int FindButtonIndex(ModWindow w, string prefix)
        {
            for (int i = 0; i < w.Count; i++)
                if (w.Items[i].Kind == ModItemKind.Button && w.Items[i].Text.StartsWith(prefix, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        private const string FoldScript =
            "ffxu.store.n = 0\n" +
            "ffxu.on('update', function()\n" +
            "  ffxu.store.n = ffxu.store.n + 1\n" +
            "  local ask = ffxu.store.n ~= 3\n" +
            "  ffxu.ui.window('w', { title = 'Airship Destinations (9/9)', collapsible = true, collapsed = ask,\n" +
            "    items = { {'text', 'row'} } })\n" +
            "  ffxu.ui.window('plain', { title = 'Plain', items = { {'text', 'x'} } })\n" +
            "  ffxu.ui.window('bare', { title = 'Bare', bare = true, collapsible = true, collapsed = true,\n" +
            "    items = { {'text', 'x'} } })\n" +
            "end)\n";

        // Lane B395: ffxu.ui.window collapsible/collapsed is additive (mod API 24). A window that never asks is not
        // collapsible.
        // A repeated ask does not undo a player click. A different ask does. A bare window cannot fold.
        [Test]
        public void ACollapsibleWindowFoldsWhenAskedAndAClickHoldsUntilTheAskChanges()
        {
            Write("fold", FoldScript, Toml("fold", 24));
            var host = Load();
            host.Fire(ModEvent.Update);
            ModWindow Win(string id)
            {
                foreach (var w in host.Windows) if (w.Id == id) return w;
                return null;
            }
            var folded = Win("w");
            Assert.That(folded, Is.Not.Null);
            Assert.That(folded.Collapsible, Is.True);
            Assert.That(folded.Collapsed, Is.True, "the mod asked for it folded");
            var plain = Win("plain");
            Assert.That(plain.Collapsible, Is.False, "a window that does not ask is unchanged");
            Assert.That(plain.Collapsed, Is.False);
            var bare = Win("bare");
            Assert.That(bare.Collapsible, Is.False, "a bare window takes no title click");
            Assert.That(bare.Collapsed, Is.False);

            // the player opens it; the mod asks for the same value again
            folded.Collapsed = false;
            host.Fire(ModEvent.Update);
            Assert.That(Win("w").Collapsed, Is.False, "the same ask does not undo the click");

            // the third update asks for the other value: the click's hold ends
            host.Fire(ModEvent.Update);
            Assert.That(Win("w").Collapsed, Is.False, "a different ask is taken");
            host.Fire(ModEvent.Update);
            Assert.That(Win("w").Collapsed, Is.True, "asking for folded again folds it");
            Assert.That(Win("plain").Collapsed, Is.False);
        }

    }
}
