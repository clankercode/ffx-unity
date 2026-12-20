// FFXU (lane B447 seymour-pyreflies): the cutscene deaths that release Remastered pyreflies, one table row each.
using System;
using FFXU.Api;
using FFXU.Runtime.Effects.Remaster;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class CutsceneDeathsTests
    {
        [Test]
        public void SeymourOnGagazetIsARow()
        {
            int i = CutsceneDeaths.Find("mtgz02", "m142");
            Assert.That(i, Is.GreaterThanOrEqualTo(0), "Seymour Flux's end in mtgz02 releases pyreflies");
            var row = CutsceneDeaths.Rows[i];
            Assert.That(row.Map, Is.EqualTo("mtgz02"));
            Assert.That(row.Model, Is.EqualTo("m142"));
            Assert.That(row.Bursts, Is.GreaterThanOrEqualTo(2), "a whole bunch: more than one death's worth");
            Assert.That(row.Flies, Is.EqualTo(0), "counted from the body's real size (B581), not a fixed number");
            int most = CutsceneDeaths.FliesPerBurst(in row);
            Assert.That(row.Bursts * most, Is.LessThanOrEqualTo(PyreSmoke.MaxBurstFlies), "within the shared fly budget (B210)");
            Assert.That(most, Is.GreaterThanOrEqualTo(100), "each burst may reach a big body's swarm (B581)");
        }

        [Test]
        public void OtherRoomsAndModelsAreNotRows()
        {
            Assert.That(CutsceneDeaths.Find("mtgz02", "c001"), Is.EqualTo(-1), "Tidus in the same scene is not");
            Assert.That(CutsceneDeaths.Find("mtgz01", "m142"), Is.EqualTo(-1), "the same model elsewhere is not");
            Assert.That(CutsceneDeaths.Find(null, "m142"), Is.EqualTo(-1));
            Assert.That(CutsceneDeaths.Find("mtgz02", null), Is.EqualTo(-1));
            Assert.That(CutsceneDeaths.Find("", ""), Is.EqualTo(-1));
        }

        [Test]
        public void EveryRowIsWellFormed()
        {
            Assert.That(CutsceneDeaths.Rows.Length, Is.GreaterThan(0));
            for (int i = 0; i < CutsceneDeaths.Rows.Length; i++)
            {
                var r = CutsceneDeaths.Rows[i];
                Assert.That(r.Map, Has.Length.EqualTo(6), $"row {i}: a level code such as mtgz02");
                Assert.That(r.Model, Has.Length.EqualTo(4), $"row {i}: a model code such as m142");
                Assert.That(r.Bursts, Is.InRange(1, PyreSmoke.Bursts), $"row {i}");
                Assert.That(r.Flies, Is.InRange(0, PyreSmoke.MaxFlies), $"row {i}: 0 = from the body");
                Assert.That(r.Bursts * Math.Max(r.Flies, CutsceneDeaths.FliesPerBurst(in r)), Is.LessThanOrEqualTo(PyreSmoke.MaxBurstFlies), $"row {i}");
                Assert.That(r.Spacing, Is.GreaterThan(0f), $"row {i}");
                Assert.That(CutsceneDeaths.Find(r.Map, r.Model), Is.EqualTo(i), $"row {i} is found as itself");
            }
        }

        // ---- when a row fires: the game's own fade of the body during a scene --------------------------------------

        [Test]
        public void TheFadeStartsWhenTheGameLowersTheBodysAlpha()
        {
            Assert.That(CutsceneDeaths.FadeStarts(previous: 1f, now: 0.9f, battle: false, drawn: true), Is.True);
            Assert.That(CutsceneDeaths.FadeStarts(previous: 1f, now: 1f, battle: false, drawn: true), Is.False, "a still body");
            Assert.That(CutsceneDeaths.FadeStarts(previous: 0.5f, now: 0.6f, battle: false, drawn: true), Is.False, "a fade in");
            Assert.That(CutsceneDeaths.FadeStarts(previous: 1f, now: 0.9f, battle: true, drawn: true), Is.False,
                "a battle death is B109/B428's");
            Assert.That(CutsceneDeaths.FadeStarts(previous: 1f, now: 0.9f, battle: false, drawn: false), Is.False,
                "a body the game does not draw");
            Assert.That(CutsceneDeaths.FadeStarts(previous: 1f, now: 0.995f, battle: false, drawn: true), Is.False,
                "noise below the threshold");
        }

        [Test]
        public void BurstsAreSpreadOverTheFade()
        {
            var r = CutsceneDeaths.Rows[CutsceneDeaths.Find("mtgz02", "m142")];
            Assert.That(CutsceneDeaths.BurstsDue(in r, 0f), Is.EqualTo(1), "the first goes as the fade starts");
            Assert.That(CutsceneDeaths.BurstsDue(in r, r.Spacing * 0.5f), Is.EqualTo(1));
            Assert.That(CutsceneDeaths.BurstsDue(in r, r.Spacing * 1.01f), Is.EqualTo(2));
            Assert.That(CutsceneDeaths.BurstsDue(in r, r.Spacing * 100f), Is.EqualTo(r.Bursts), "never more than the row's");
            Assert.That(CutsceneDeaths.BurstsDue(in r, -1f), Is.EqualTo(0));
            Assert.That(CutsceneDeaths.BurstsDue(in r, float.NaN), Is.EqualTo(0));
        }
        // ---- the watcher over snapshots (review of B447) --------------------------------------------------------------

        private static Snapshot Seymour(uint update, float alpha, bool drawn, string level = "/map/mtgz/mtgz02/")
        {
            var s = new Snapshot { Update = update, World = new World { Level = level } };
            s.Actors.Add(new Actor { Slot = 8, Model = "m142", Alpha = alpha, Drawn = drawn });
            return s;
        }

        [Test]
        public void AFadeInAfterTheBodyWasHiddenIsNotADeath()
        {
            var smoke = new PyreSmoke(null);
            try
            {
                var w = new CutsceneDeaths.Watcher();
                // hidden at full alpha (a scene sets the body up), then shown at a low alpha to fade it in
                w.Tick(Seymour(100, 1f, drawn: false), 1f / 30, null, smoke);
                w.Tick(Seymour(101, 0.1f, drawn: true), 1f / 30, null, smoke);
                w.Tick(Seymour(102, 0.3f, drawn: true), 1f / 30, null, smoke);
                Assert.That(w.Played, Is.EqualTo(0), "a body coming in is not a body going");
                // the real end still fires: drawn whole, then its alpha falls
                w.Tick(Seymour(103, 1f, drawn: true), 1f / 30, null, smoke);
                w.Tick(Seymour(104, 0.97f, drawn: true), 1f / 30, null, smoke);
                Assert.That(w.Played, Is.EqualTo(1));
            }
            finally { smoke.Dispose(); }
        }

        [Test]
        public void ALoadInTheSameRoomEndsTheFadeUnderWay()
        {
            var smoke = new PyreSmoke(null);
            try
            {
                var w = new CutsceneDeaths.Watcher();
                w.Tick(Seymour(6474, 1f, drawn: true), 1f / 30, null, smoke);
                w.Tick(Seymour(6475, 0.97f, drawn: true), 1f / 30, null, smoke);
                Assert.That(w.Played, Is.EqualTo(1), "the fade's first burst");
                // a save of the same room loaded: the updates go back, the body is whole
                w.Tick(Seymour(5000, 1f, drawn: true), 1f, null, smoke);
                w.Tick(Seymour(5001, 1f, drawn: true), 1f, null, smoke);
                Assert.That(w.Played, Is.EqualTo(1), "no burst of the old fade after the load");
            }
            finally { smoke.Dispose(); }
        }

        [Test]
        public void TheHeldBodyIsLetGoWhenTheBurstsEndAndOnKill()
        {
            var smoke = new PyreSmoke(null);
            try
            {
                smoke.HoldBodyForTest(8, 10);
                Assert.That(smoke.HeldBodyPoints, Is.EqualTo(10));
                smoke.Kill();
                Assert.That(smoke.HeldBodyPoints, Is.EqualTo(0), "a room change, F7 or quit (all Kill) let the body go");

                var w = new CutsceneDeaths.Watcher();
                w.Tick(Seymour(1, 1f, drawn: true), 1f / 30, null, smoke);
                w.Tick(Seymour(2, 0.97f, drawn: true), 1f / 30, null, smoke);
                smoke.HoldBodyForTest(8, 10);
                for (uint u = 3; u < 60; u++) w.Tick(Seymour(u, 0.5f, drawn: false), 1f / 30, null, smoke);
                var row = CutsceneDeaths.Rows[CutsceneDeaths.Find("mtgz02", "m142")];
                Assert.That(w.Played, Is.EqualTo(row.Bursts));
                Assert.That(smoke.HeldBodyPoints, Is.EqualTo(0), "the last burst lets the body go");
            }
            finally { smoke.Dispose(); }
        }
    }
}
