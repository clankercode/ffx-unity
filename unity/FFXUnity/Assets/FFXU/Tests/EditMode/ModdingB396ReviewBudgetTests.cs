// FFXU (review of lane B396, primer-scan-budget): the sandbox after "host work is not the mod's". A mod that only
// calls host functions in a loop is still stopped once its credit is spent; one real host call within its credit is
// not; the lazy primer lists stay read-only and each read of last() sees its own scan.
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [Test]
        public void AModLoopingOnAHostCallIsStoppedOnceItsHostCreditIsSpent()
        {
            // review B396: host work is credited (not counted as steps). A call that does little but call
            // ffxu.primers.holding must still meet its deadline once its credit is spent. 1,000 calls are ~7-10k
            // instructions of the mod's own, under FreeSteps (20,000): before the fix that excused the whole loop (1,000
            // rankings of 5,000 saves) however long it ran; each host call now counts HostCallSteps for its Lua side.
            var svc = new PrimerCheatServices { Known = 0x3 };
            _services = svc;
            svc.Result = ManySavesScan(ManySaves);
            svc.Last = svc.Result;
            Write("hostloop", @"
ffxu.on('update', function() end)
ffxu.on('primers_changed', function()
  for i = 1, 1000 do ffxu.primers.holding(0x03fffffc, 64) end
  ffxu.log('finished')
end)
", Api23Toml("hostloop"));
            var host = Load();
            var m = host.Find("hostloop");
            Assert.That(m.Running, Is.True, m.Error);
            for (int i = 0; i < ModHost.WarmUpCalls; i++) host.Fire(ModEvent.Update);
            double was = ModBudget.MostHostCreditMs;
            ModBudget.MostHostCreditMs = 0;
            try { WithTinyEventBudget(() => host.Fire(ModEvent.PrimersChanged)); }
            finally { ModBudget.MostHostCreditMs = was; }
            Assert.That(m.Running, Is.False, "1,000 rankings of 5,000 saves ran on with no credit left");
            Assert.That(m.Error, Does.Contain("budget"));
            Assert.That(svc.Logs("hostloop"), Has.None.EqualTo("finished"));
        }

        [Test]
        public void HostWorkWithinItsCreditStillDoesNotStopAMod()
        {
            // the lane's rule holds: one host call of real work, credited, inside a tiny budget
            var svc = new PrimerCheatServices { Known = 0x3 };
            _services = svc;
            svc.Result = ManySavesScan(ManySaves);
            svc.Last = svc.Result;
            Write("onecall", @"
ffxu.on('update', function() end)
ffxu.on('primers_changed', function()
  local h = ffxu.primers.holding(0x03fffffc, 64)
  ffxu.log('rows ' .. #h.rows)
end)
", Api23Toml("onecall"));
            var host = Load();
            var m = host.Find("onecall");
            for (int i = 0; i < ModHost.WarmUpCalls; i++) host.Fire(ModEvent.Update);
            WithTinyEventBudget(() => host.Fire(ModEvent.PrimersChanged));
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(svc.Logs("onecall"), Does.Contain("rows 64"));
        }

        [Test]
        public void TheLazyListsCannotBeChangedAndEachReadOfLastSeesItsOwnScan()
        {
            var svc = new PrimerCheatServices { Known = 0x3 };
            _services = svc;
            svc.Result = ScanOf(("Save 2", "Anywhere", 2, 0x7), ("Save 1", "Anywhere", 1, 0x1));
            svc.Last = svc.Result;
            Write("poke", @"
local r = ffxu.primers.last()
local tries = {
  function() rawset(r.saves, 1, 'x') end,
  function() table.insert(r.saves, 'x') end,
  function() table.remove(r.saves) end,
  function() setmetatable(r.saves, nil) end,
  function() r.holders[1] = {} end,
  function() rawset(r.holders[1], 1, 99) end,
  function() r.saves[1].count = 99 end,
}
local refused = 0
for _, f in ipairs(tries) do if not pcall(f) then refused = refused + 1 end end
ffxu.log('refused ' .. refused .. ' of ' .. #tries)
ffxu.log('after ' .. r.saves[1].count .. ' ' .. #r.holders[1] .. ' ' .. r.holders[1][1])
first = r
", Api23Toml("poke"));
            var host = Load();
            var m = host.Find("poke");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = svc.Logs("poke");
            Assert.That(logs, Does.Contain("refused 7 of 7"));
            Assert.That(logs, Does.Contain("after 3 2 1"), "the rows read after the tries are the scan's");

            // a new scan: last() is a new value; the one read before still shows its own scan, not the new one
            svc.Result = ScanOf(("Save 9", "Anywhere", 9, 0x3ffffff));
            svc.Last = svc.Result;
            Write("poke", @"
ffxu.on('update', function()
  local r = ffxu.primers.last()
  ffxu.log('new ' .. #r.saves .. ' ' .. r.saves[1].name)
end)
", Api23Toml("poke"));
            host.Reload("poke");
            host.Fire(ModEvent.Update);
            Assert.That(svc.Logs("poke"), Does.Contain("new 1 Save 9"));
        }
    }
}
