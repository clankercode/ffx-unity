// FFXU (lane B447 seymour-pyreflies): the cutscene deaths that release Remastered pyreflies, one table row each.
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
            Assert.That(row.Bursts * row.Flies, Is.LessThanOrEqualTo(PyreSmoke.MaxBurstFlies), "within the shared fly budget (B210)");
            Assert.That(row.Flies, Is.InRange(PyreSmoke.Flies, PyreSmoke.MaxFlies));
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
                Assert.That(r.Bursts * r.Flies, Is.LessThanOrEqualTo(PyreSmoke.MaxBurstFlies), $"row {i}");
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
    }
}
