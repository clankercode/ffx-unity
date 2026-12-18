// FFXU (review of lane B396, primer-scan-budget): ffxu.task. All mods' tasks share one per-frame cap and take turns;
// tasks go with their mod over a hundred reloads; a task's error stops its mod with one log line.
using System;
using System.Collections.Generic;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [Test]
        public void TasksShareOnePerFrameCapAndEveryTaskGetsItsTurn()
        {
            // review B396: 8 tasks a mod, 3 mods, each slice just under its own budget: before the fix every task ran
            // every frame (24 slices a frame); with the shared cap a frame stops once the cap is used, and the next
            // frame starts where it stopped, so every task still runs
            for (int k = 0; k < 3; k++)
            {
                Write("busy" + k, @"
for n = 1, 8 do
  ffxu.task(function()
    while true do
      local x = 0
      for j = 1, 200 do x = x + j end
      ffxu.yield()
    end
  end)
end
", Api23Toml("busy" + k));
            }
            var host = Load();
            Assert.That(host.TasksRunning, Is.EqualTo(24));
            double was = ModHost.TaskFrameBudgetMs;
            ModHost.TaskFrameBudgetMs = 0; // the cap reached by the first resume: one slice a frame
            try
            {
                for (int frame = 0; frame < 24; frame++)
                {
                    host.ResumeTasks();
                    Assert.That(host.TasksResumedLastFrame, Is.EqualTo(1), "one slice a frame once the cap is used");
                }
            }
            finally { ModHost.TaskFrameBudgetMs = was; }
            foreach (var m in host.Mods)
            {
                Assert.That(m.Running, Is.True, m.Error);
                for (int t = 0; t < m.TaskCount; t++)
                    Assert.That(m.TaskResumes(t), Is.EqualTo(1), m.Id + ": every task had its turn once in 24 frames");
            }
        }

        [Test]
        public void TasksGoWithTheirModOverAHundredReloads()
        {
            Write("reloader", @"
for n = 1, 8 do ffxu.task(function() while true do ffxu.yield() end end) end
", Api23Toml("reloader"));
            var host = Load();
            Assert.That(host.TasksRunning, Is.EqualTo(8));
            var old = new List<WeakReference>();
            for (int i = 0; i < 100; i++)
            {
                var m = host.Find("reloader");
                if (i % 10 == 0) old.Add(new WeakReference(m));
                host.ResumeTasks();
                host.Reload("reloader");
                Assert.That(host.TasksRunning, Is.EqualTo(8), "the old mod's tasks went with it: reload " + i);
            }
            host.SetEnabled("reloader", false);
            Assert.That(host.TasksRunning, Is.EqualTo(0), "a mod turned off keeps no task");
            host.ResumeTasks();
            // Lane B543: a few rounds of collection, not one. Release 244's full run found one of the ten alive after one
            // round; 240 runs under load and every run alone found none. What the editor's threads still name clears
            // when they have run; a leak is alive after every round (see Garbage).
            int alive = Garbage.AliveAfter(old, 4, out int rounds);
            Assert.That(alive, Is.EqualTo(0), "no reloaded mod (and its tasks' scripts) is kept alive (" + rounds + " rounds of collection)");
        }

        [Test]
        public void ATaskThatErrsStopsItsModWithOneLogLine()
        {
            Write("oops", @"
ffxu.task(function() ffxu.yield(); error('broken slice') end)
ffxu.task(function() while true do ffxu.yield() end end)
", Api23Toml("oops"));
            var host = Load();
            var m = host.Find("oops");
            for (int frame = 0; frame < 5; frame++) host.ResumeTasks();
            Assert.That(m.Running, Is.False);
            Assert.That(m.Error, Does.Contain("broken slice"));
            Assert.That(m.TaskCount, Is.EqualTo(0));
            Assert.That(_services.Errors.FindAll(e => e.Contains("broken slice")), Has.Count.EqualTo(1), "one error line, not a storm");
        }
    }
}
