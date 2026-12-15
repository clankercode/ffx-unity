// FFXU (lane B396, primer-scan-budget): ffxu.task (mod API 23) runs long work a slice a frame, each slice on its own
// budget; the lazy lists of ffxu.primers.last(); the mods' log ring that Esc › Mods › Logs shows.
using System;
using System.Collections.Generic;
using FFXU.Modding;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private static string Api23Toml(string id) => Toml(id, 23);

        [Test]
        public void ATaskDoesTenBudgetsOfWorkInYieldedSlicesAndFinishes()
        {
            // 50 slices of ~4,000 steps: 10× the work one call may do (FreeSteps) with the budget made as small as can be
            Write("worker", @"
local done = 0
ffxu.task(function()
  for slice = 1, 50 do
    local x = 0
    for j = 1, 1000 do x = x + j end
    done = slice
    if slice % 2 == 0 then ffxu.yield() else coroutine.yield() end
  end
  ffxu.log('done ' .. done)
end)
", Api23Toml("worker"));
            var host = Load();
            var m = host.Find("worker");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(host.TasksRunning, Is.EqualTo(1));
            long most = 0;
            WithTinyEventBudget(() =>
            {
                for (int frame = 0; frame < 60 && host.TasksRunning > 0; frame++)
                {
                    host.ResumeTasks();
                    most = Math.Max(most, m.BudgetSteps);
                }
            });
            Assert.That(m.Running, Is.True, "no slice ran past its budget: " + m.Error);
            Assert.That(_services.Logs("worker"), Does.Contain("done 50"));
            Assert.That(host.TasksRunning, Is.EqualTo(0), "a finished task is gone");
            Assert.That(most, Is.LessThan(ModBudget.FreeSteps), "each slice is under one call's work");
        }

        [Test]
        public void ATaskThatNeverYieldsIsStoppedWithItsModAndTheTasksGo()
        {
            Write("hog", @"
ffxu.task(function() coroutine.yield() end)
ffxu.task(function() while true do end end)
", Api23Toml("hog"));
            var host = Load();
            var m = host.Find("hog");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(m.TaskCount, Is.EqualTo(2));
            WithTinyEventBudget(() => host.ResumeTasks());
            Assert.That(m.Running, Is.False);
            Assert.That(m.Error, Does.Contain("budget"));
            Assert.That(m.Error, Does.Contain("task"));
            Assert.That(m.TaskCount, Is.EqualTo(0), "the mod's tasks stop with it");
            Assert.That(host.TasksRunning, Is.EqualTo(0));
            host.ResumeTasks(); // nothing left to run, nothing thrown
        }

        [Test]
        public void TasksAreCappedAndNeedAFunctionAndAreAnApi23Call()
        {
            Write("many", @"
for i = 1, 8 do assert(ffxu.task(function() coroutine.yield() end) == true) end
local ok, why = ffxu.task(function() end)
ffxu.log('ninth ' .. tostring(ok) .. ' ' .. tostring(why))
local bad = pcall(ffxu.task, 'not a function')
ffxu.log('string ' .. tostring(bad))
ffxu.log('yield ' .. tostring(ffxu.yield == coroutine.yield))
", Api23Toml("many"));
            Write("old", "ffxu.log('task ' .. type(ffxu.task) .. ' holding ' .. type(ffxu.primers.holding))", Api18Toml("old", false));
            var host = Load();
            Assert.That(host.Find("many").Running, Is.True, host.Find("many").Error);
            Assert.That(_services.Logs("many"), Does.Contain("ninth nil " + ModHost.MaxTasksPerMod + " tasks are already running"));
            Assert.That(_services.Logs("many"), Does.Contain("string false"));
            Assert.That(_services.Logs("many"), Does.Contain("yield true"), "ffxu.yield is coroutine.yield");
            Assert.That(_services.Logs("old"), Does.Contain("task nil holding nil"), "API 23 calls are not there for older mods");
        }

        [Test]
        public void LastIsTheSameShapeWithLazyListsAndHoldingRanksOnTheHost()
        {
            var svc = new PrimerCheatServices { Known = 0x3 };
            _services = svc;
            svc.Result = ScanOf(("Save 250", "Anywhere", 250, 0x01ff_ffff), ("Save 200", "Anywhere", 200, 0x7f),
                ("Autosave", "Classic", 0, 0x0180_0000));
            svc.Last = svc.Result;
            Write("lazy", @"
local r = ffxu.primers.last()
local names = {}
for i, s in ipairs(r.saves) do names[#names + 1] = i .. '=' .. s.name .. '/' .. s.count end
ffxu.log('saves ' .. #r.saves .. ' ' .. table.concat(names, ','))
local n = 0
for k, v in pairs(r.holders[3]) do n = n + 1 end
ffxu.log('holders3 ' .. #r.holders[3] .. ' ' .. n .. ' first ' .. r.holders[3][1] .. ' none ' .. tostring(r.holders[3][9]))
ffxu.log('write ' .. tostring(pcall(function() r.saves[1] = 1 end)) .. ' ' .. tostring(pcall(function() r.saves[1].name = 'x' end)))
ffxu.log('meta ' .. tostring(getmetatable(r.saves)))
local h = ffxu.primers.holding(0x03fffffc, 2)
ffxu.log('holding ' .. h.total .. ' ' .. #h.rows .. ' ' .. h.rows[1].name .. ':' .. h.rows[1].count .. ':' .. h.rows[1].index
  .. ' ' .. h.rows[2].name .. ':' .. h.rows[2].count .. ':' .. string.format('%x', h.rows[2].mask))
", Api23Toml("lazy"));
            var host = Load();
            var m = host.Find("lazy");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = svc.Logs("lazy");
            Assert.That(logs, Does.Contain("saves 3 1=Save 250/25,2=Save 200/7,3=Autosave/2"));
            Assert.That(logs, Does.Contain("holders3 2 2 first 1 none nil"));
            Assert.That(logs, Does.Contain("write false false"), "read-only, rows too");
            Assert.That(logs, Does.Contain("meta false"));
            Assert.That(logs, Does.Contain("holding 3 2 Save 250:23:1 Save 200:5:7c"));
        }

        [Test]
        public void TheModLogKeepsTheLastThousandLinesInOrderAndFiltersByMod()
        {
            ModLogBook.ResetForTest();
            try
            {
                long t0 = new DateTime(2026, 12, 15, 20, 1, 2).Ticks;
                ModLogBook.Add("a", "Mod A", "first", false, t0);
                ModLogBook.Add("b", null, "oops", true, t0);
                Assert.That(ModLogBook.Count, Is.EqualTo(2));
                Assert.That(ModLogBook.Get(0).Format(), Is.EqualTo("20:01:02 · Mod A · first"));
                Assert.That(ModLogBook.Get(1).ModName, Is.EqualTo("b"), "no name: the id");
                Assert.That(ModLogBook.Text(null), Is.EqualTo("20:01:02 · Mod A · first\n[error] 20:01:02 · b · oops\n"));
                int v = ModLogBook.Version;
                for (int i = 0; i < ModLogBook.Capacity + 5; i++) ModLogBook.Add(i % 2 == 0 ? "a" : "c", "Mod", "line " + i, false, t0);
                Assert.That(ModLogBook.Version, Is.GreaterThan(v));
                Assert.That(ModLogBook.Count, Is.EqualTo(ModLogBook.Capacity), "the oldest go");
                Assert.That(ModLogBook.Get(0).Text, Is.EqualTo("line 5"), "oldest first");
                Assert.That(ModLogBook.Get(ModLogBook.Capacity - 1).Text, Is.EqualTo("line " + (ModLogBook.Capacity + 4)), "newest last");
                var into = new List<int>();
                ModLogBook.Filter("c", into);
                Assert.That(into.Count, Is.EqualTo(ModLogBook.Capacity / 2));
                foreach (int i in into) Assert.That(ModLogBook.Get(i).ModId, Is.EqualTo("c"));
                ModLogBook.Filter(null, into);
                Assert.That(into.Count, Is.EqualTo(ModLogBook.Capacity));
                var ids = new List<string>();
                var names = new List<string>();
                ModLogBook.Mods(ids, names);
                Assert.That(ids, Is.EquivalentTo(new[] { "a", "c" }), "a and b fell out of the ring");
                ModLogBook.Clear();
                Assert.That(ModLogBook.Count, Is.EqualTo(0));
                Assert.That(ModLogBook.Text(null), Is.Empty);
            }
            finally { ModLogBook.ResetForTest(); }
        }

        [Test]
        public void AddingALogLineAllocatesNothingOnceTheRingIsFull()
        {
            ModLogBook.ResetForTest();
            try
            {
                const string id = "a", name = "Mod A", text = "steady";
                for (int i = 0; i < ModLogBook.Capacity; i++) ModLogBook.Add(id, name, text, false, i);
                int blocks = Allocations.Least(() =>
                {
                    for (int i = 0; i < 1000; i++) ModLogBook.Add(id, name, text, i % 7 == 0, i);
                });
                Assert.That(blocks, Is.EqualTo(0), "a full ring takes a line without a GC allocation");
            }
            finally { ModLogBook.ResetForTest(); }
        }
    }
}
