// FFXU (lane flakes-291-reliability): a test's mod host says why a mod did not load, and no test that is not about the load budget fails on it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Release 291: <c>AutoRunUntilTests.EndReasonReachesTheModWindowAndToast</c> found no <c>autorun</c> window, and
    /// nothing said that the mod which draws it had been stopped while it loaded. A fixture's <c>CreateHost</c> ends in
    /// <see cref="BundledRunning"/>, so such a failure names the mod and carries its own error.
    /// </summary>
    internal static class ModHostLoads
    {
        /// <summary>
        /// Fails when a bundled mod that is switched on is not running, with that mod's error. The mods a test wrote
        /// itself are left alone: some are there to fail.
        /// </summary>
        internal static ModHost BundledRunning(this ModHost host)
        {
            StringBuilder stopped = null;
            foreach (var mod in host.Mods)
            {
                if (!mod.Bundled || !mod.Enabled || mod.Running) continue;
                stopped ??= new StringBuilder();
                stopped.Append("\n").Append(mod.Id).Append(": ")
                    .Append(string.IsNullOrEmpty(mod.Error) ? "stopped without an error" : mod.Error);
            }
            if (stopped != null) Assert.Fail("a bundled mod did not load:" + stopped);
            return host;
        }
    }

    public sealed partial class ModdingTests
    {
        /// <summary>
        /// Services on a machine that holds the test's thread up while a mod loads: the bind of its first key takes
        /// <see cref="StallMs"/>, longer than the 500 ms a test's load was given when release 291 failed.
        /// </summary>
        private sealed class StallingServices : Services, IModServices
        {
            internal const int StallMs = 700;
            internal int Stalls;

            string IModServices.BindKey(string modId, string modName, string name, string key, string label)
            {
                if (Stalls++ == 0) Thread.Sleep(StallMs);
                return BindKey(modId, modName, name, key, label);
            }
        }

        [Test]
        public void AStalledMachineDoesNotStopAModWhileItLoads()
        {
            // Release 291's failure without its load: smart-autobattle was stopped for "loading: over its 500 ms budget"
            // because the machine held the test's thread up. The mod here has done the work a call may always do (a mod
            // under it is excused whatever the clock says) when the stall comes, and has the clock read again after it.
            var services = new StallingServices();
            _services = services;
            Write("busy", "for i = 1, " + ModBudget.FreeSteps + " do end\nffxu.keys.bind('go', 'K')\nfor i = 1, "
                + 4 * ModBudget.ClockEvery + " do end", Toml("busy", 2));
            var mod = Load().Find("busy");
            Assert.That(services.Stalls, Is.EqualTo(1), "the load was held up");
            Assert.That(mod.Running, Is.True, mod.Error);
        }

        [Test]
        public void TheClockAloneStopsALoadThatNeverEnds()
        {
            // The load budget itself, apart from the tests that only need a mod loaded: its time has already run out, so
            // the clock stops the load at the first read past the work a call may always do, far under the cap.
            double loadBudget = ModHost.LoadBudgetMs;
            ModHost.LoadBudgetMs = 0;
            try
            {
                Write("slow", "while true do end");
                var mod = Load().Find("slow");
                Assert.That(mod.Running, Is.False);
                Assert.That(mod.StoppedForBudget, Is.True);
                Assert.That(mod.Error, Does.Contain("loading: over its 0 ms budget"));
                Assert.That(mod.Budget.TrippedByLimit, Is.False, "stopped by its clock, not by the cap");
                Assert.That(mod.Budget.Steps, Is.InRange(ModBudget.FreeSteps, ModBudget.FreeSteps + ModBudget.ClockEvery));
            }
            finally { ModHost.LoadBudgetMs = loadBudget; }
        }

        [Test]
        public void ABundledModThatDidNotLoadIsNamedWithItsError()
        {
            string bundled = Path.Combine(_dir, ".bundled");
            void Bundled(string id, string lua, string extra = "")
            {
                Directory.CreateDirectory(Path.Combine(bundled, id));
                File.WriteAllText(Path.Combine(bundled, id, "mod.toml"), Toml(id, 1, extra));
                File.WriteAllText(Path.Combine(bundled, id, "main.lua"), lua);
            }
            Bundled("fine", "ffxu.log('up')");
            Bundled("off", "error('never run')", "enabled = false\n");
            Write("own-broken", "error('a test may write a mod that fails')");
            var host = new ModHost(_services, _state, null, () => 0);
            host.LoadAll(_dir, bundled);
            Assert.That(host.BundledRunning(), Is.SameAs(host), "what runs, what is off and the test's own mods are fine");

            Bundled("broken", "error('no such table')");
            host.LoadAll(_dir, bundled);
            var said = Assert.Throws<AssertionException>(() => host.BundledRunning());
            Assert.That(said.Message, Does.Contain("broken: ").And.Contain("no such table"));
            Assert.That(said.Message, Does.Not.Contain("own-broken").And.Not.Contain("fine:").And.Not.Contain("off:"));
        }
    }
}
