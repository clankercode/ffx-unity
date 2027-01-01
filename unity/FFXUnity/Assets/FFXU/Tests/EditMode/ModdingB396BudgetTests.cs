// FFXU (lane B396, primer-scan-budget): host work must not be charged to a mod's budget. A scan of thousands of saves
// read by a handler, and the bundled Primer Helper drawing it, stay within their 4 ms budget (counted in steps, not
// wall clock); a mod stopped for its budget is told plainly; Primer Helper is on by default, once, for old settings.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.Saves;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>The owner has ~2,200 saves; the brief asks for 5,000 to stay well under the budget.</summary>
        private const int ManySaves = 5000;

        /// <summary><paramref name="count"/> synthetic saves ("Save 1".."Save N"), each holding a spread of letters.</summary>
        private static PrimerScanResult ManySavesScan(int count)
        {
            var rows = new List<PrimerSaveRow>(count);
            uint x = 0x9e3779b9;
            for (int i = 0; i < count; i++)
            {
                x ^= x << 13; x ^= x >> 17; x ^= x << 5;
                rows.Add(new PrimerSaveRow { Name = "Save " + (i + 1), Book = i % 2 == 0 ? "Anywhere" : "Classic", Slot = i + 1, Bits = x & Primers.All });
            }
            return PrimerScanResult.From(rows);
        }

        /// <summary>
        /// The event budget made as small as can be: a call is stopped as soon as it passes <see cref="ModBudget.FreeSteps"/>
        /// of its own work, whatever the machine's speed. A call under FreeSteps is never stopped, so the test is the count.
        /// </summary>
        private static void WithTinyEventBudget(Action body)
        {
            double was = ModHost.EventBudgetMs;
            ModHost.EventBudgetMs = 0.0001;
            try { body(); }
            finally { ModHost.EventBudgetMs = was; }
        }

        /// <summary>
        /// Every budget's time has already run out: a runaway call is stopped by the clock's first read past
        /// <see cref="ModBudget.FreeSteps"/> of its work. For tests of what follows from the stop, or of what a call is
        /// charged: under the test assembly's minute of load budget a runaway goes on to
        /// <see cref="ModBudget.MostInstructions"/>, half a second to three each
        /// (<see cref="AnEndlessLoopIsStoppedWithinItsBudget"/> is the one that goes there).
        /// </summary>
        internal static void WithTheClockRunOut(Action body)
        {
            double load = ModHost.LoadBudgetMs, events = ModHost.EventBudgetMs;
            ModHost.LoadBudgetMs = ModHost.EventBudgetMs = 0;
            try { body(); }
            finally { ModHost.LoadBudgetMs = load; ModHost.EventBudgetMs = events; }
        }

        [Test]
        public void AScanOfFiveThousandSavesReadByAHandlerStaysWithinItsBudget()
        {
            var svc = new PrimerCheatServices { Known = 0x3 };
            _services = svc;
            Write("reader", @"
ffxu.on('update', function() end)
ffxu.on('primers_scanned', function()
  local r = ffxu.primers.last()
  ffxu.log('read:' .. r.scanned .. ':' .. #r.saves .. ':' .. r.saves[#r.saves].name .. ':' .. #r.holders[3] .. ':' .. r.best[1])
end)
", Api18Toml("reader", false));
            var host = Load();
            var m = host.Find("reader");
            Assert.That(m.Running, Is.True, m.Error);
            for (int i = 0; i < ModHost.WarmUpCalls; i++) host.Fire(ModEvent.Update); // the warm-up calls get the load budget
            svc.Result = ManySavesScan(ManySaves);
            svc.Fresh = 1;
            Assert.That(host.FinishPrimerScan(), Is.True);
            WithTinyEventBudget(() => host.Fire(ModEvent.PrimersScanned));
            Assert.That(m.Running, Is.True, "the handler read the result within its budget: " + m.Error);
            Assert.That(svc.Logs("reader"), Has.Some.StartsWith("read:" + ManySaves + ":" + ManySaves + ":Save " + ManySaves + ":"));
            // B396: FFXU's own work building the result (one table a save, each wrapped read-only) is not the mod's
            Assert.That(m.BudgetSteps, Is.LessThan(ModBudget.FreeSteps / 4),
                $"the handler's own work must not grow with the saves ({m.BudgetSteps} steps for {ManySaves} saves)");
        }

        [Test]
        public void PrimerHelperDrawsFiveThousandSavesWithinItsBudgetAndListsTheBestRows()
        {
            var svc = new PrimerCheatServices { Allowed = false, Known = 0x3 };
            _services = svc;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            _state.Map = 265;
            _state.CompilationSphere = true;
            var host = new ModHost(_services, _state, id => id == "primer-helper" ? true : (bool?)false, () => 0);
            host.LoadAll(_dir, bundledDir);
            var mod = host.Find("primer-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            for (int i = 0; i < ModHost.WarmUpCalls; i++) host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "the window shows on the compilation sphere's screen");

            var scan = ManySavesScan(ManySaves);
            svc.Result = scan;
            svc.Fresh = 1;
            Assert.That(host.FinishPrimerScan(), Is.True);
            WithTinyEventBudget(() => host.Fire(ModEvent.PrimersScanned));
            Assert.That(mod.Running, Is.True, "Primer Helper drew 5,000 saves within its budget: " + mod.Error);
            Assert.That(mod.BudgetSteps, Is.LessThan(ModBudget.FreeSteps), $"{mod.BudgetSteps} steps to draw {ManySaves} saves");

            // the rows: the 8 saves holding the most missing primers (ties: the first listed), then one "more" row
            uint missing = Primers.All & ~0x3u;
            var ranked = new List<(int Index, int Count)>();
            for (int i = 0; i < scan.Saves.Count; i++)
            {
                int n = Primers.Count(scan.Saves[i].Bits & missing);
                if (n > 0) ranked.Add((i, n));
            }
            ranked.Sort((a, b) => a.Count != b.Count ? b.Count.CompareTo(a.Count) : a.Index.CompareTo(b.Index));
            var want = new List<string>();
            for (int i = 0; i < 8; i++) want.Add($"{scan.Saves[ranked[i].Index].Name} ({ranked[i].Count})");
            want.Add($"... {ranked.Count - 8} more saves");
            var win = mod.OpenWindows[0];
            int listIdx = FindItemById(win, "saves");
            Assert.That(listIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(win.Items[listIdx].Rows, Is.EqualTo(want));

            // another row: its own primers; still within budget
            WithTinyEventBudget(() => host.Click(win, listIdx, 2));
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Texts(mod.OpenWindows[0]), Does.Contain(scan.Saves[ranked[1].Index].Name + " holds Primer "));
            // the Esc › Mods actions are kept
            Assert.That(host.RunAction("primer-helper", "scan-saves"), Is.Null);
            Assert.That(svc.Scans, Is.EqualTo(1));
        }

        [Test]
        public void AModStoppedForItsBudgetIsToldPlainlyAndComesBackFromItsRow()
        {
            Write("slowpoke", "ffxu.on('update', function() while true do end end)", Toml("slowpoke").Replace("Mod slowpoke", "Slow Poke"));
            var host = Load();
            var m = host.Find("slowpoke");
            WithTheClockRunOut(() => host.Fire(ModEvent.Update));
            Assert.That(m.Running, Is.False);
            Assert.That(m.Error, Does.Contain("budget"), "the detail stays");
            Assert.That(m.Error, Does.StartWith("took too long and was stopped"), "the Mods page's line says it plainly");
            var toasts = _services.Calls.FindAll(c => c.StartsWith("toast slowpoke: ", StringComparison.Ordinal));
            Assert.That(toasts, Has.Count.EqualTo(1));
            Assert.That(host.ToastWhole("slowpoke"), Is.EqualTo("Slow Poke took too long and was stopped; see Mods › Logs"),
                "the toast says so plainly (not 'an endless loop?')");
            Assert.That(_services.Errors, Has.Some.Contains("took too long"), "the log says it too");

            // the row turns it on again, at once: no restart of FFXU
            host.SetEnabled("slowpoke", true);
            var again = host.Find("slowpoke");
            Assert.That(again.Running, Is.True, again.Error);
            Assert.That(again.Error, Is.Empty);
        }

        [Test]
        public void PrimerHelperIsOnByDefault()
        {
            string toml = Path.Combine(Application.streamingAssetsPath, "mods", "primer-helper", "mod.toml");
            var manifest = ModManifest.Parse(File.ReadAllText(toml), "primer-helper", out string error);
            Assert.That(manifest, Is.Not.Null, error);
            Assert.That(manifest.Enabled, Is.True, "Primer Helper is on by default (the owner, 2026-12-15)");
            Assert.That(manifest.Cheats, Is.True, "its learning still needs Allow cheat mods");
        }

        [Test]
        public void OldSettingsGetPrimerHelperOnOnceAndAnOffChoiceStays()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-primer-default-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "settings.json");
                // untouched: no choice at all, so the mod's own default (now on) decides
                File.WriteAllText(path, "{\"FrameLimit\":60,\"EnabledMods\":[],\"DisabledMods\":[]}");
                var untouched = UserSettings.Load(dir);
                Assert.That(untouched.EnabledMods, Is.Empty);
                Assert.That(untouched.DisabledMods, Is.Empty);
                Assert.That(untouched.ModDefaultsVersion, Is.EqualTo(1));

                // turned on before (an entry against the old default Off): on now is the default, so the entry goes,
                // as Esc › Mods would have written it; other mods' entries stay
                File.WriteAllText(path, "{\"FrameLimit\":60,\"EnabledMods\":[\"primer-helper\",\"other\"],\"DisabledMods\":[]}");
                var wasOn = UserSettings.Load(dir);
                Assert.That(wasOn.EnabledMods, Is.EqualTo(new[] { "other" }));
                Assert.That(wasOn.DisabledMods, Is.Empty);

                // turned off by choice (an explicit entry): stays off
                File.WriteAllText(path, "{\"FrameLimit\":60,\"EnabledMods\":[],\"DisabledMods\":[\"primer-helper\"]}");
                var off = UserSettings.Load(dir);
                Assert.That(off.DisabledMods, Is.EqualTo(new[] { "primer-helper" }), "a player's Off stays");

                // once: a file saved after the change is never migrated again (an On chosen later is kept)
                off.EnabledMods = new[] { "primer-helper" };
                off.DisabledMods = new string[0];
                off.Save(dir);
                var again = UserSettings.Load(dir);
                Assert.That(again.EnabledMods, Is.EqualTo(new[] { "primer-helper" }));
                Assert.That(again.ModDefaultsVersion, Is.EqualTo(1));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
