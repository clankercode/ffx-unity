using NUnit.Framework;
using FFXU.Runtime.Media;

namespace FFXU.Tests
{
    /// <summary>The opening story movie (the Otherworld match) plays for players; only automated runs skip it.</summary>
    public sealed class OpeningMovieSkipTests
    {
        [Test]
        public void PlayersSeeIt() => Assert.That(MovieView.SkipsOpeningMovie(false, false, null), Is.False);

        [Test]
        public void AutomatedRunsSkipIt() => Assert.That(MovieView.SkipsOpeningMovie(true, false, null), Is.True);

        [Test]
        public void SkipIntroOffPlaysItInAnAutomatedRun() => Assert.That(MovieView.SkipsOpeningMovie(true, false, "off"), Is.False);

        [Test]
        public void SkipIntroOnSkipsIt() => Assert.That(MovieView.SkipsOpeningMovie(false, false, "on"), Is.True);

        [Test]
        public void SkipOpeningSkipsIt() => Assert.That(MovieView.SkipsOpeningMovie(false, true, null), Is.True);
    }
}
