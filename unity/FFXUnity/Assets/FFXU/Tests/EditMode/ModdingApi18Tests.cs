// FFXU (lane B365, primer-scan): mod API 18 tests — read-only Al Bhed primer state (ffxu.primers), the scan of every
// save (ffxu.primers.scan / last), cheat-gated learning (ffxu.cheats.learn_primers), the compilation sphere's own
// screen (show = "sphere", ffxu.state.compilation_sphere), API 17 isolation, and the bundled primer-helper mod.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Modding;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private class PrimerCheatServices : Services, IModCheats, IModPrimers, IModPrimerCheats
        {
            public bool Allowed;
            public int Known = -1;
            public string ScanRefusal, LearnRefusal;
            public int Scans, Fresh;
            public PrimerScanResult Result, Last;
            public readonly List<uint> Learns = new List<uint>();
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

            public int PrimersKnown() => Known;

            public bool StartPrimerScan(out string error)
            {
                error = ScanRefusal ?? "";
                if (ScanRefusal != null) return false;
                Scans++;
                return true;
            }

            public PrimerScanResult TakeFinishedPrimerScan(bool last)
            {
                if (last) return Last;
                if (Fresh <= 0) return null;
                Fresh--;
                Last = Result;
                return Result;
            }

            public long LearnPrimers(uint mask, out string error)
            {
                error = LearnRefusal ?? "";
                if (LearnRefusal != null) return 0;
                Learns.Add(mask);
                return _nextTicket++;
            }

            public int LearnPrimersResult(long ticket, out string json)
            {
                if (Answers.TryGetValue(ticket, out json))
                {
                    Answers.Remove(ticket);
                    return json == null ? -1 : 1;
                }
                json = "";
                return 0;
            }
        }

        private static string Api18Toml(string id, bool cheats) => Toml(id, 18, cheats ? "cheats = true\n" : "");

        private static PrimerScanResult ScanOf(params (string Name, string Book, int Slot, uint Bits)[] saves)
        {
            var rows = new List<PrimerSaveRow>();
            foreach (var s in saves)
                rows.Add(new PrimerSaveRow { Name = s.Name, Book = s.Book, Slot = s.Slot, Bits = s.Bits });
            return PrimerScanResult.From(rows);
        }

        private static string Texts(ModWindow w)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < w.Count; i++)
            {
                if (w.Items[i].Kind != ModItemKind.Text && w.Items[i].Kind != ModItemKind.List) continue;
                sb.Append('[').Append(w.Items[i].Text);
                foreach (var r in w.Items[i].Rows) sb.Append(" / ").Append(r);
                sb.Append(']');
            }
            return sb.ToString();
        }

        // ---- API 17 isolation ---------------------------------------------------------------------------------------

        [Test]
        public void Api17ModsDoNotSeeApi18PrimersSphereShowOrEvents()
        {
            Write("api17-iso",
                "ffxu.log('primers:' .. tostring(ffxu.primers) .. ':learn:' .. tostring(ffxu.cheats.learn_primers) .. ':sphere:' .. tostring(ffxu.state.compilation_sphere))\n" +
                "local ok = pcall(function() ffxu.ui.window('w', { show = 'sphere', items = {} }) end)\n" +
                "local ok1 = pcall(function() ffxu.on('primers_changed', function() end) end)\n" +
                "local ok2 = pcall(function() ffxu.on('primers_scanned', function() end) end)\n" +
                "ffxu.log('sphere:' .. tostring(ok) .. ':ev:' .. tostring(ok1) .. ':' .. tostring(ok2))",
                Toml("api17-iso", 17, "cheats = true\n"));
            var host = Load();
            Assert.That(host.Find("api17-iso").Running, Is.True, host.Find("api17-iso").Error);
            var logs = _services.Logs("api17-iso");
            Assert.That(logs, Does.Contain("primers:nil:learn:nil:sphere:nil"));
            Assert.That(logs, Does.Contain("sphere:false:ev:false:false"), "API 17 mods must not accept show = 'sphere' or the primer events");
        }

        // ---- Read-only ffxu.primers (no cheat gate) ----------------------------------------------------------------

        [Test]
        public void Api18PrimersKnownAndListReadLiveStateWithoutCheatGate()
        {
            var svc = new PrimerCheatServices { Allowed = false, Known = 0x5 };
            _services = svc;
            Write("reader", @"
local known, err = ffxu.primers.known()
local list, lerr = ffxu.primers.list()
ffxu.log('known:' .. known .. ':' .. tostring(err) .. ':count:' .. ffxu.primers.count)
ffxu.log('list:' .. #list .. ':' .. list[1].n .. ':' .. list[1].numeral .. ':' .. tostring(list[1].known) .. ':' .. tostring(list[2].known) .. ':' .. tostring(list[3].known) .. ':' .. list[26].n .. ':' .. list[26].numeral .. ':' .. tostring(list[26].known))
local again = ffxu.primers.list()
local ro1 = pcall(function() list[3].known = false end)
local ro2 = pcall(function() list[27] = {} end)
local ro3 = pcall(function() ffxu.primers.known = nil end)
ffxu.log('cache:' .. tostring(again == list) .. ':ro:' .. tostring(ro1) .. ':' .. tostring(ro2) .. ':' .. tostring(ro3))
local first = list
ffxu.on('primers_changed', function()
  local k = ffxu.primers.known()
  local now = ffxu.primers.list()
  ffxu.log('changed:' .. tostring(k) .. ':' .. tostring(now == first) .. ':' .. tostring(now and now[2].known))
end)
", Api18Toml("reader", false));
            Write("nogame", @"
ffxu.menu.action('check', 'Check', function()
  local k, e = ffxu.primers.known()
  local l, le = ffxu.primers.list()
  ffxu.log('res:' .. tostring(k) .. ':' .. tostring(e) .. ':' .. tostring(l) .. ':' .. tostring(le))
end)
", Api18Toml("nogame", false));
            var host = Load();
            Assert.That(host.Find("reader").Running, Is.True, host.Find("reader").Error);
            Assert.That(host.Find("nogame").Running, Is.True, host.Find("nogame").Error);
            var logs = svc.Logs("reader");
            Assert.That(logs, Does.Contain("known:5:nil:count:26"));
            Assert.That(logs, Does.Contain("list:26:1:I:true:false:true:26:XXVI:false"));
            Assert.That(logs, Does.Contain("cache:true:ro:false:false:false"), "the list is one cached read-only table while the letters do not change");

            svc.Known = 0x7;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(svc.Logs("reader"), Does.Contain("changed:7:false:true"));

            svc.Known = -1;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(svc.Logs("reader"), Does.Contain("changed:nil:false:nil"));
            Assert.That(host.RunAction("nogame", "check"), Is.Null);
            Assert.That(svc.Logs("nogame"), Does.Contain("res:nil:no game is loaded:nil:no game is loaded"));
        }

        [Test]
        public void Api18PrimersWithoutTheServiceSaySo()
        {
            Write("plain", @"
local k, e = ffxu.primers.known()
local ok, why = ffxu.primers.scan()
local l, le = ffxu.primers.last()
ffxu.log('res:' .. tostring(k) .. ':' .. tostring(e) .. ':' .. tostring(ok) .. ':' .. tostring(why) .. ':' .. tostring(l) .. ':' .. tostring(le))
", Api18Toml("plain", false));
            var host = Load();
            Assert.That(host.Find("plain").Running, Is.True, host.Find("plain").Error);
            Assert.That(_services.Logs("plain"), Does.Contain("res:nil:primer data is not available in this FFXU:nil:primer data is not available in this FFXU:nil:primer data is not available in this FFXU"));
        }

        // ---- ffxu.primers.scan --------------------------------------------------------------------------------------

        [Test]
        public void Api18ScanRunsOnceFiresTheEventAndCachesAReadOnlyResult()
        {
            var svc = new PrimerCheatServices { Allowed = false };
            _services = svc;
            Write("scanner", @"
local first = nil
ffxu.on('primers_scanned', function()
  local r = ffxu.primers.last()
  if r == nil then
    ffxu.log('noresult')
    return
  end
  if first == nil then
    first = r
    ffxu.log('event:' .. r.union_count .. ':' .. r.scanned .. ':' .. r.saves[1].name .. ':' .. r.best[1] .. ':' .. r.holders[3][1] .. ':' .. r.missing .. ':' .. r.union)
    local ro1 = pcall(function() r.saves[1].name = 'x' end)
    local ro2 = pcall(function() r.holders = nil end)
    local ro3 = pcall(function() r.saves[1] = {} end)
    ffxu.log('ro:' .. tostring(ro1) .. ':' .. tostring(ro2) .. ':' .. tostring(ro3))
  else
    ffxu.log('same:' .. tostring(r == first))
  end
end)
ffxu.log('last0:' .. tostring(ffxu.primers.last()))
ffxu.menu.action('go', 'Go', function()
  ffxu.log('scan:' .. tostring(ffxu.primers.scan(function(r)
    ffxu.log('cb:' .. tostring(r.error) .. ':' .. r.saves[#r.saves].name .. ':' .. r.saves[1].book .. ':' .. r.saves[1].slot)
  end)))
end)
ffxu.menu.action('again', 'Again', function()
  local ok, why = ffxu.primers.scan()
  ffxu.log('again:' .. tostring(ok) .. ':' .. tostring(why))
end)
ffxu.menu.action('bad', 'Bad', function()
  ffxu.log('bad:' .. tostring(pcall(function() ffxu.primers.scan(1) end)))
end)
", Api18Toml("scanner", false));
            var host = Load();
            var m = host.Find("scanner");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(svc.Logs("scanner"), Does.Contain("last0:nil"), "nothing was scanned yet");

            Assert.That(host.RunAction("scanner", "bad"), Is.Null);
            Assert.That(svc.Logs("scanner"), Does.Contain("bad:false"), "the callback must be a function");
            Assert.That(host.RunAction("scanner", "go"), Is.Null);
            Assert.That(svc.Scans, Is.EqualTo(1));
            Assert.That(svc.Logs("scanner"), Does.Contain("scan:true"));
            Assert.That(host.PendingPrimerScans, Is.EqualTo(1));

            // a scan already running is the service's refusal, passed on as nil, reason
            svc.ScanRefusal = "a scan is already running";
            Assert.That(host.RunAction("scanner", "again"), Is.Null);
            Assert.That(svc.Logs("scanner"), Does.Contain("again:nil:a scan is already running"));
            Assert.That(svc.Scans, Is.EqualTo(1));
            svc.ScanRefusal = null;

            // nothing finished yet: the event sees no result (last() is nil; a mod looks before it indexes)
            host.Fire(ModEvent.PrimersScanned);
            Assert.That(svc.Logs("scanner"), Does.Contain("noresult"), "no result before the scan finished");
            Assert.That(svc.Logs("scanner"), Does.Not.Contain("event:"));

            svc.Result = ScanOf(("Save 200", "Anywhere", 200, 0x1f), ("Q-3", "Quick", -1, 0x4), ("Autosave", "Classic", 0, 0x0));
            svc.Fresh = 1;
            Assert.That(host.FinishPrimerScan(), Is.True, "the finished scan is taken once");
            Assert.That(host.FinishPrimerScan(), Is.False, "and not twice");
            Assert.That(host.PendingPrimerScans, Is.EqualTo(0));
            host.Fire(ModEvent.PrimersScanned);
            var logs = svc.Logs("scanner");
            Assert.That(logs, Does.Contain("event:5:3:Save 200:1:1:21:31"));
            Assert.That(logs, Does.Contain("ro:false:false:false"), "the result, its saves and its holders are read-only");
            Assert.That(logs, Does.Contain("cb:nil:Autosave:Anywhere:200"), "the mod's callback gets the result");

            host.Fire(ModEvent.PrimersScanned);
            Assert.That(svc.Logs("scanner"), Does.Contain("same:true"), "last() keeps the last result's table");
        }

        // ---- Cheat-gated ffxu.cheats.learn_primers ------------------------------------------------------------------

        [Test]
        public void Api18LearnPrimersEnforcesCheatGatesAndLogsOneToastPerGrant()
        {
            var svc = new PrimerCheatServices { Allowed = false, Known = 0x4 };
            _services = svc;
            Write("no-manifest", @"
local ok, why = ffxu.cheats.learn_primers('all')
ffxu.log('noman:' .. tostring(ok) .. ':' .. tostring(why))
", Api18Toml("no-manifest", false));
            Write("cheater", @"
ffxu.menu.action('one', 'One', function()
  local ok, why = ffxu.cheats.learn_primers(3, function(r)
    ffxu.log('cb1:' .. tostring(r.ok) .. ':' .. r.added_count .. ':' .. r.already_count .. ':' .. tostring(r.added_list[1]) .. ':' .. tostring(r.already_list[1]))
  end)
  ffxu.log('one:' .. tostring(ok) .. ':' .. tostring(why))
end)
ffxu.menu.action('all', 'All', function()
  local ok = ffxu.cheats.learn_primers('all', function(r) ffxu.log('cball:' .. tostring(r.ok) .. ':' .. r.mask_after) end)
  ffxu.log('all:' .. tostring(ok))
end)
ffxu.menu.action('refused', 'Refused', function()
  ffxu.cheats.learn_primers(5, function(r) ffxu.log('cbref:' .. tostring(r.ok) .. ':' .. tostring(r.error)) end)
end)
ffxu.menu.action('many', 'Many', function()
  for i = 1, 9 do ffxu.cheats.learn_primers(i) end
end)
ffxu.menu.action('bad', 'Bad', function()
  local ok = pcall(function() ffxu.cheats.learn_primers(0) end)
  local ok2 = pcall(function() ffxu.cheats.learn_primers(27) end)
  local ok3 = pcall(function() ffxu.cheats.learn_primers() end)
  local ok4 = pcall(function() ffxu.cheats.learn_primers({ 26, 'x' }) end)
  local ok5 = pcall(function() ffxu.cheats.learn_primers(1, 'not a function') end)
  ffxu.log('bad:' .. tostring(ok) .. ':' .. tostring(ok2) .. ':' .. tostring(ok3) .. ':' .. tostring(ok4) .. ':' .. tostring(ok5))
end)
ffxu.menu.action('batch', 'Batch', function()
  local ok = ffxu.cheats.learn_primers({ 26, 1 })
  ffxu.log('batch:' .. tostring(ok))
end)
", Api18Toml("cheater", true));

            var host = Load();
            Assert.That(host.Find("no-manifest").Running, Is.True, host.Find("no-manifest").Error);
            Assert.That(host.Find("cheater").Running, Is.True, host.Find("cheater").Error);
            Assert.That(svc.Logs("no-manifest"), Has.Some.Contains("noman:false:"));
            Assert.That(svc.Learns, Is.Empty);

            // Allow cheat mods OFF -> refused with one toast, nothing sent
            int toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "one"), Is.Null);
            Assert.That(svc.Learns, Is.Empty);
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1), "exactly one refusal toast");
            Assert.That(svc.Logs("cheater"), Has.Some.Contains("one:false:"));

            // Allow cheat mods ON, but in battle: refused here, one toast, nothing sent
            svc.Allowed = true;
            _state.Battle = true;
            toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "one"), Is.Null);
            Assert.That(svc.Learns, Is.Empty);
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1));
            Assert.That(svc.Logs("cheater"), Does.Contain("one:false:not in battle"));

            // No game loaded: refused here with that reason
            _state.Battle = false;
            svc.Known = -1;
            toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "one"), Is.Null);
            Assert.That(svc.Learns, Is.Empty);
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1));
            Assert.That(svc.Logs("cheater"), Does.Contain("one:false:no game is loaded"));

            // Bad asks are script errors, nothing is sent
            svc.Known = 0x4;
            Assert.That(host.RunAction("cheater", "bad"), Is.Null);
            Assert.That(svc.Logs("cheater"), Does.Contain("bad:false:false:false:false:false"));
            Assert.That(svc.Learns, Is.Empty);

            // Learn primer III (bit 2) -> ticket 1 -> one toast on answer, with the callback's result
            toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "one"), Is.Null);
            Assert.That(svc.Learns, Is.EqualTo(new uint[] { 1u << 2 }));
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(0), "the toast waits for the game thread's answer");
            svc.Answers[1] = "{\"ok\":true,\"mask_asked\":4,\"mask_before\":0,\"mask_after\":4,\"added\":4,\"already\":0}";
            host.PollCheats();
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1), "exactly one toast per grant");
            Assert.That(svc.Logs("cheater"), Does.Contain("cb1:true:1:0:3:nil"));
            Assert.That(svc.Logs("cheater"), Does.Contain("cheat learn primers: learned Primer III"));

            // Learn all 26 -> ticket 2 (0x03ffffff): the 25 new ones and the one known are told apart
            toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "all"), Is.Null);
            Assert.That(svc.Learns[1], Is.EqualTo(0x03ff_ffffu));
            svc.Answers[2] = "{\"ok\":true,\"mask_asked\":67108863,\"mask_before\":4,\"mask_after\":67108863,\"added\":67108859,\"already\":4}";
            host.PollCheats();
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1));
            Assert.That(svc.Logs("cheater"), Does.Contain("cball:true:67108863"));
            Assert.That(svc.Calls, Has.Some.Contains("learned 25 primers"));

            // A table of primer numbers
            Assert.That(host.RunAction("cheater", "batch"), Is.Null);
            Assert.That(svc.Learns[2], Is.EqualTo((1u << 25) | 1u));
            svc.Answers[3] = "{\"ok\":true,\"mask_asked\":33554433,\"mask_before\":67108863,\"mask_after\":67108863,\"added\":0,\"already\":33554433}";
            host.PollCheats();
            Assert.That(svc.Calls, Has.Some.Contains("all 2 already known"));

            // The game thread's refusal (a save being written): one toast, the callback says why
            toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "refused"), Is.Null);
            Assert.That(svc.Learns[3], Is.EqualTo(1u << 4));
            svc.Answers[4] = "{\"ok\":false,\"error\":\"not while a save is written or loaded\",\"mask_after\":67108863}";
            host.PollCheats();
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1), "one toast on the game thread's refusal");
            Assert.That(svc.Logs("cheater"), Does.Contain("cbref:false:not while a save is written or loaded"));
            Assert.That(svc.Calls, Has.Some.Contains("refused: not while a save is written or loaded"));

            // The service's own refusal at once is the reason
            svc.LearnRefusal = "the game is not running";
            toastsBefore = CountToasts(svc, "cheater");
            Assert.That(host.RunAction("cheater", "one"), Is.Null);
            Assert.That(svc.Learns.Count, Is.EqualTo(4));
            Assert.That(CountToasts(svc, "cheater") - toastsBefore, Is.EqualTo(1));
            Assert.That(svc.Logs("cheater"), Does.Contain("one:false:the game is not running"));
            svc.LearnRefusal = null;

            // At most 8 grants wait at once
            Assert.That(host.RunAction("cheater", "many"), Is.Null);
            Assert.That(svc.Learns.Count, Is.EqualTo(4 + 8));
            Assert.That(svc.Logs("cheater"), Has.Some.Contains("8 grants are already waiting for the game"));
        }

        [Test]
        public void Api18LearnPrimersScannedNeedsAFinishedScanAndSendsItsUnion()
        {
            var svc = new PrimerCheatServices { Allowed = true, Known = 0x4 };
            _services = svc;
            Write("scanned", @"
ffxu.menu.action('scanned', 'Scanned', function()
  local ok, why = ffxu.cheats.learn_primers('scanned')
  ffxu.log('scanned:' .. tostring(ok) .. ':' .. tostring(why))
end)
", Api18Toml("scanned", true));
            var host = Load();
            Assert.That(host.Find("scanned").Running, Is.True, host.Find("scanned").Error);

            Assert.That(host.RunAction("scanned", "scanned"), Is.Null);
            Assert.That(svc.Logs("scanned"), Does.Contain("scanned:false:no saves were scanned yet"));
            Assert.That(svc.Learns, Is.Empty);

            svc.Result = ScanOf(("Autosave", "Anywhere", 0, 0x0));
            svc.Fresh = 1;
            host.FinishPrimerScan();
            Assert.That(host.RunAction("scanned", "scanned"), Is.Null);
            Assert.That(svc.Logs("scanned"), Does.Contain("scanned:false:your saves hold no primers"));

            svc.Result = ScanOf(("Save 3", "Anywhere", 3, 0x1f), ("Save 9", "Anywhere", 9, 0x3));
            svc.Fresh = 1;
            host.FinishPrimerScan();
            svc.Known = 0x1f;
            Assert.That(host.RunAction("scanned", "scanned"), Is.Null);
            Assert.That(svc.Logs("scanned"), Does.Contain("scanned:false:your saves hold no primer you do not know yet"));

            // with letters missing: the union of the saves (the game learns the ones not known yet)
            svc.Known = 0x4;
            Assert.That(host.RunAction("scanned", "scanned"), Is.Null);
            Assert.That(svc.Learns, Is.EqualTo(new uint[] { 0x1fu }));
            string last = null;
            foreach (var l in svc.Logs("scanned")) last = l;
            Assert.That(last, Is.EqualTo("scanned:true:nil"), "sent: no refusal this time");
            svc.Answers[1] = "{\"ok\":true,\"mask_asked\":31,\"mask_before\":4,\"mask_after\":31,\"added\":27,\"already\":4}";
            host.PollCheats();
            Assert.That(svc.Calls, Has.Some.Contains("learned 4 primers (I, II, IV, V)"), "the game learned the 4 not known");
        }

        // ---- The compilation sphere's own screen --------------------------------------------------------------------

        [Test]
        public void Api18WindowVisibilityShowsSphereWindowsOnlyOnTheCompilationSphereScreen()
        {
            // In the field, on the battle field and in the game's menus a "sphere" window stays shut
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Sphere, false, false, false, false, false), Is.False);
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Sphere, false, false, false, true, false), Is.False);
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Sphere, false, false, false, false, true), Is.False);

            // On the compilation sphere's screen only "sphere" windows show: the game's own panel has the middle
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Sphere, false, false, false, false, false, true), Is.True);
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Sphere | ModShow.Field, false, false, false, false, false, true), Is.True);
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Field, false, false, false, false, false, true), Is.False);
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Always, false, false, false, false, false, true), Is.False);
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Password, false, false, true, false, false, true), Is.False,
                "the name-entry rule comes first: nothing shows over a rename dialog");
            Assert.That(ModWindowVisibility.ShouldShow(ModShow.Sphere, true, false, false, false, false, true), Is.False,
                "the Esc menu, a movie or the map still hides everything");
        }

        [Test]
        public void Api18SphereOverlayStaysAboveTheGameUiAndUnderTheEscMenu()
        {
            var root = new VisualElement();
            var gameUi = new VisualElement { name = "game-ui" };
            var nameEntry = new VisualElement { name = "name-entry-layer" };
            var menu = UiOrder.MarkFront(new VisualElement { name = "pause-layer" });
            var toast = UiOrder.MarkFront(new VisualElement { name = "save-notice-safe" });
            root.Add(gameUi);
            root.Add(nameEntry);
            root.Add(menu);
            root.Add(toast);

            var overSphere = new VisualElement { name = "mod-windows-sphere" };
            root.Add(overSphere);
            UiOrder.PlaceUnderFront(overSphere);
            Assert.That(root.IndexOf(overSphere), Is.GreaterThan(root.IndexOf(gameUi)), "above the game's own save panel and its dimmer");
            Assert.That(root.IndexOf(overSphere), Is.GreaterThan(root.IndexOf(nameEntry)));
            Assert.That(root.IndexOf(overSphere), Is.LessThan(root.IndexOf(menu)), "under the Esc menu");
            Assert.That(root.IndexOf(overSphere), Is.LessThan(root.IndexOf(toast)), "under toasts");

            // The Esc menu settling (Ui.KeepMenuAbove, every frame it is up) leaves the overlay where it is
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(0));
            Assert.That(root.IndexOf(overSphere), Is.LessThan(root.IndexOf(menu)));
            Assert.That(root.IndexOf(overSphere), Is.GreaterThan(root.IndexOf(gameUi)));

            // A late non-front layer added on top of everything is no reason to move the overlay (it sits right
            // already, as PlaceUnderFront says); the Esc menu's settle, every frame it is up, puts the latecomer behind
            // itself, and the overlay keeps its place
            var late = new VisualElement { name = "late-layer" };
            root.Add(late);
            Assert.That(UiOrder.PlaceUnderFront(overSphere), Is.False);
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(1));
            Assert.That(root.IndexOf(late), Is.LessThan(root.IndexOf(menu)), "the latecomer goes behind the Esc menu");
            Assert.That(root.IndexOf(overSphere), Is.EqualTo(2), "above the game's own save panel, the name entry and the dimmer");
            Assert.That(root.IndexOf(overSphere), Is.LessThan(root.IndexOf(menu)));
            Assert.That(root.IndexOf(overSphere), Is.LessThan(root.IndexOf(toast)));
            Assert.That(UiOrder.SphereOverlayLayerName, Is.EqualTo("mod-windows-sphere"));
        }

        // ---- The bundled primer-helper mod --------------------------------------------------------------------------

        [Test]
        public void Api18BundledPrimerHelperWindowScanAndGrants()
        {
            var svc = new PrimerCheatServices { Allowed = false, Known = 0x3 };
            _services = svc;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            string tomlPath = Path.Combine(bundledDir, "primer-helper", "mod.toml");
            Assert.That(File.Exists(tomlPath), Is.True, "bundled primer-helper/mod.toml must exist");
            var manifest = ModManifest.Parse(File.ReadAllText(tomlPath), "primer-helper", out string parseErr);
            Assert.That(manifest, Is.Not.Null, parseErr);
            Assert.That(manifest.Api, Is.EqualTo(27), "lane B399: the guide reads place names (ffxu.places, API 27)");
            Assert.That(manifest.Enabled, Is.True, "lane B396: on by default (its learning still needs Allow cheat mods)");
            Assert.That(manifest.Cheats, Is.True);

            _state.Map = 265;
            _state.CompilationSphere = false;
            var host = new ModHost(_services, _state, id => id == "primer-helper" ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            var mod = host.Find("primer-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);

            // A field room: closed until toggled from Esc › Mods
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Is.Empty, "the window stays closed off the compilation sphere's screen");
            Assert.That(host.RunAction("primer-helper", "toggle-window"), Is.Null);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var win = mod.OpenWindows[0];
            Assert.That(win.Show.HasFlag(ModShow.Field), Is.True);
            Assert.That(win.Show.HasFlag(ModShow.Sphere), Is.True);
            Assert.That(win.Title, Does.Contain("(2/26)"), "primers I and II are known (0x3)");
            Assert.That(Texts(win), Does.Contain("[Missing: III, IV, V, VI, VII, VIII, IX, X]"));
            Assert.That(Texts(win), Does.Contain("[XI, XII, XIII, XIV, XV, XVI, XVII, XVIII]"));
            Assert.That(Texts(win), Does.Contain("[XIX, XX, XXI, XXII, XXIII, XXIV, XXV, XXVI]"), "the missing primers by number, 8 a line");
            Assert.That(Texts(win), Does.Contain("[Your saves were not scanned yet.]"));
            Assert.That(Texts(win), Does.Contain("[Allow cheat mods in Settings › Mods to learn.]"));
            int scanIdx = FindButtonIndex(win, "Scan all my saves");
            Assert.That(scanIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(FindButtonIndex(win, "Learn all primers from my saves"), Is.LessThan(0), "nothing to learn from before a scan");
            Assert.That(FindButtonIndex(win, "Learn all 26 (24 left)"), Is.GreaterThanOrEqualTo(0));
            Assert.That(FindItemById(win, "saves"), Is.LessThan(0), "no saves list before a scan");

            // The compilation sphere's own screen: the same window, now for that screen too
            _state.CompilationSphere = true;
            host.Fire(ModEvent.PrimersChanged);

            // Scan
            host.Click(win, scanIdx);
            Assert.That(svc.Scans, Is.EqualTo(1));
            Assert.That(Texts(win), Does.Contain("[Scanning every save…]"), "the window says so at once");
            svc.Result = ScanOf(("Save 250", "Anywhere", 250, 0x01ff_ffff), ("Save 200", "Anywhere", 200, 0x7f), ("Autosave", "Classic", 0, 0x0180_0000));
            svc.Fresh = 1;
            Assert.That(host.FinishPrimerScan(), Is.True);
            host.Fire(ModEvent.PrimersScanned);
            win = mod.OpenWindows[0];
            Assert.That(win.Title, Does.Contain("(2/26)"));
            int listIdx = FindItemById(win, "saves");
            Assert.That(listIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(win.Items[listIdx].Rows, Is.EqualTo(new[] { "Save 250 (23)", "Save 200 (5)", "Autosave (2)" }),
                "one row a save that holds a missing primer, the save holding the most first");
            Assert.That(Texts(win), Does.Contain("[Save 250 holds Primer III, IV, V, VI, VII, VIII, IX, X]"));
            Assert.That(Texts(win), Does.Contain("[XI, XII, XIII, XIV, XV, XVI, XVII, XVIII]"));
            Assert.That(Texts(win), Does.Contain("[XIX, XX, XXI, XXII, XXIII, XXIV, XXV]"), "the last line: what is left");
            Assert.That(FindButtonIndex(win, "Scan all my saves again"), Is.GreaterThanOrEqualTo(0));
            int learnSavesIdx = FindButtonIndex(win, "Learn all primers from my saves (23)");
            Assert.That(learnSavesIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(FindButtonIndex(win, "Learn all 26 (24 left)"), Is.GreaterThanOrEqualTo(0));

            // Another row: what that save holds
            host.Click(win, listIdx, 2);
            Assert.That(Texts(win), Does.Contain("[Save 200 holds Primer III, IV, V, VI, VII]"));
            Assert.That(Texts(win), Does.Not.Contain("Save 250 holds"));

            // Learn from my saves with Allow cheat mods OFF -> refused, 1 toast, nothing sent
            learnSavesIdx = FindButtonIndex(win, "Learn all primers from my saves (23)");   // the redraw moved the items
            Assert.That(learnSavesIdx, Is.GreaterThanOrEqualTo(0));
            int toasts = CountToasts(svc, "primer-helper");
            host.Click(win, learnSavesIdx);
            Assert.That(svc.Learns, Is.Empty);
            Assert.That(CountToasts(svc, "primer-helper") - toasts, Is.EqualTo(1));

            // Allow cheat mods ON -> the union of the saves goes to the game
            svc.Allowed = true;
            host.Click(win, learnSavesIdx);
            Assert.That(svc.Learns, Is.EqualTo(new uint[] { 0x01ff_ffffu }));
            svc.Answers[1] = "{\"ok\":true,\"mask_asked\":33554431,\"mask_before\":3,\"mask_after\":33554431,\"added\":33554428,\"already\":3}";
            toasts = CountToasts(svc, "primer-helper");
            host.PollCheats();
            Assert.That(CountToasts(svc, "primer-helper") - toasts, Is.EqualTo(1));
            Assert.That(svc.Calls, Has.Some.Contains("learned 23 primers"));
            Assert.That(win.Title, Does.Contain("(2/26)"), "the window waits for the letters to change");

            // The game now knows 25: one left, and no save holds it
            svc.Known = 0x01ff_ffff;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(win.Title, Does.Contain("(25/26)"));
            Assert.That(Texts(win), Does.Contain("[Missing: XXVI]"));
            Assert.That(Texts(win), Does.Contain("[No scanned save holds a primer you are missing.]"));
            Assert.That(FindItemById(win, "saves"), Is.LessThan(0));
            Assert.That(FindButtonIndex(win, "Learn all primers from my saves"), Is.LessThan(0));
            int learnAllIdx = FindButtonIndex(win, "Learn all 26 (1 left)");
            Assert.That(learnAllIdx, Is.GreaterThanOrEqualTo(0));

            // Learn all 26
            host.Click(win, learnAllIdx);
            Assert.That(svc.Learns[1], Is.EqualTo(0x03ff_ffffu));
            svc.Answers[2] = "{\"ok\":true,\"mask_asked\":67108863,\"mask_before\":33554431,\"mask_after\":67108863,\"added\":33554432,\"already\":33554431}";
            toasts = CountToasts(svc, "primer-helper");
            host.PollCheats();
            Assert.That(CountToasts(svc, "primer-helper") - toasts, Is.EqualTo(1));
            svc.Known = 0x03ff_ffff;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(win.Title, Does.Contain("(26/26)"));
            Assert.That(Texts(win), Does.Contain("[All 26 primers known.]"), "said plainly");
            Assert.That(FindButtonIndex(win, "Learn all 26"), Is.LessThan(0));
            Assert.That(FindButtonIndex(win, "Learn all primers from my saves"), Is.LessThan(0));

            // Leaving the compilation sphere's screen: the pinned window stays; the toggle closes it
            _state.CompilationSphere = false;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            Assert.That(host.RunAction("primer-helper", "toggle-window"), Is.Null);
            Assert.That(mod.OpenWindows, Is.Empty);
            Assert.That(host.RunAction("primer-helper", "scan-saves"), Is.Null);
            Assert.That(svc.Scans, Is.EqualTo(2), "Esc › Mods can start the scan with the window shut");

            // Unpinned: the window comes with the compilation sphere's screen and goes with it
            _state.CompilationSphere = true;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            Assert.That(mod.OpenWindows[0].Show.HasFlag(ModShow.Sphere), Is.True);
            _state.CompilationSphere = false;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Is.Empty);

            // In battle: Esc › Mods learning refuses with one toast and sends nothing
            _state.Battle = true;
            int before = svc.Learns.Count;
            toasts = CountToasts(svc, "primer-helper");
            Assert.That(host.RunAction("primer-helper", "learn-all"), Is.Null);
            Assert.That(svc.Learns.Count, Is.EqualTo(before));
            Assert.That(CountToasts(svc, "primer-helper") - toasts, Is.EqualTo(1));
        }

        [Test]
        public void Api18PrimerHelperAllocatesNothingWhileNothingChanges()
        {
            var svc = new PrimerCheatServices { Allowed = false, Known = 0x3 };
            _services = svc;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            _state.Map = 265;
            _state.CompilationSphere = true;
            var host = new ModHost(_services, _state, id => id == "primer-helper" ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            var mod = host.Find("primer-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            svc.Result = ScanOf(("Save 250", "Anywhere", 250, 0x01ff_ffff));
            svc.Fresh = 1;
            host.FinishPrimerScan();
            host.Fire(ModEvent.PrimersScanned);
            Assert.That(mod.OpenWindows[0].Items[FindItemIndex(mod.OpenWindows[0], ModItemKind.List)].Rows.Count, Is.EqualTo(1));

            for (int i = 0; i < 10; i++) host.Fire(ModEvent.Update);
            Assert.That(Allocations.Least(() => host.Fire(ModEvent.Update)), Is.EqualTo(0), "no update handler: nothing runs between events");
            // the runtime fires primers_changed when the letters, the cheat setting or the screen changed. With nothing
            // changed the handler makes no UI call (calling a Lua handler is MoonSharp's own cost, not the mod's), and
            // costs far less than the redraw changed letters cause
            int ui = mod.UiCallsMade;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.UiCallsMade, Is.EqualTo(ui), "a primers_changed with the same letters, cheat state and screen must not redraw");
            int idle = Allocations.Least(() => host.Fire(ModEvent.PrimersChanged));
            int redraw = Allocations.Least(() => { svc.Known = svc.Known == 0x7 ? 0xb : 0x7; host.Fire(ModEvent.PrimersChanged); });
            Assert.That(mod.UiCallsMade, Is.GreaterThan(ui), "changed letters redraw");
            Assert.That(mod.Running, Is.True, "the redraws ran without error: " + mod.Error);
            Assert.That(idle, Is.LessThan(redraw), "an unchanged event is the Lua call alone; changed letters redraw the window");

            _state.CompilationSphere = false;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Is.Empty);
            int closed = mod.UiCallsMade;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.UiCallsMade, Is.EqualTo(closed), "closed: nothing to do");
        }
    }
}
