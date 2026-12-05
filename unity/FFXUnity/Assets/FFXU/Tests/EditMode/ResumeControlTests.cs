using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Media;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B42 (resume-control): a session starts with no input turn. <c>GameInput.Turn</c> was initialised from
    /// <c>TurnIdentity</c>, declared after it, so C#'s textual order of static initialisers gave it the zero vector: in the
    /// game's camera every arrow, WASD, d-pad and stick was turned into nothing until a camera mode's change set it.
    /// </summary>
    public sealed class ResumeControlTests
    {
        [Test]
        public void TheInputTurnStartsAsTheIdentity()
        {
            // run GameInput's static initialisers again, as a fresh session does (other tests may have set Turn)
            typeof(GameInput).TypeInitializer!.Invoke(null, null);
            Assert.That(GameInput.TurnIdentity, Is.EqualTo(new Vector4(1, 0, 0, 1)));
            Assert.That(GameInput.Turn, Is.EqualTo(GameInput.TurnIdentity), "a fresh session must start with no input turn");
        }

        [Test]
        public void TheIdentityTurnKeepsEveryDirection()
        {
            for (int bits = 1; bits < 16; bits++)
            {
                if ((bits & 3) == 3 || (bits & 12) == 12) continue; // opposite keys cancel; the game reads them as they are
                Assert.That(CameraMath.TurnDirections(bits, GameInput.TurnIdentity), Is.EqualTo(bits), $"directions {bits}");
            }
        }

        [Test]
        public void AZeroTurnLosesTheArrows()
        {
            // the bug's state, for the record: the zero vector turned Up into no direction at all
            Assert.That(CameraMath.TurnDirections(1, Vector4.zero), Is.EqualTo(0));
        }

        // ---- the second bug: a movie's view must not outlive the game's movie ----

        [Test]
        public void TheViewKeepsItsMovieWhileTheGameShowsIt()
        {
            double since = -1;
            Assert.That(MovieView.GoneFromGame(7, 1, 7, 1, ref since, 10), Is.False);
            Assert.That(since, Is.EqualTo(-1));
        }

        [Test]
        public void TheViewLetsGoAfterTheGraceWhenTheGameNamesAnotherMovieOrNone()
        {
            double since = -1;
            Assert.That(MovieView.GoneFromGame(7, 1, 0, 0, ref since, 10), Is.False, "the first frame only starts the grace");
            Assert.That(MovieView.GoneFromGame(7, 1, 0, 0, ref since, 10 + MovieView.GoneGrace / 2), Is.False);
            Assert.That(MovieView.GoneFromGame(7, 1, 0, 0, ref since, 10 + MovieView.GoneGrace), Is.True);
            since = -1;
            Assert.That(MovieView.GoneFromGame(7, 1, 7, 2, ref since, 20), Is.False);
            Assert.That(MovieView.GoneFromGame(7, 1, 7, 2, ref since, 20 + MovieView.GoneGrace), Is.True, "a later open of the same player");
        }

        [Test]
        public void AMovieBackInTheGameRestartsTheGrace()
        {
            double since = -1;
            MovieView.GoneFromGame(7, 1, 0, 0, ref since, 10);
            Assert.That(MovieView.GoneFromGame(7, 1, 7, 1, ref since, 10.5), Is.False);
            Assert.That(since, Is.EqualTo(-1));
            Assert.That(MovieView.GoneFromGame(7, 1, 0, 0, ref since, 10.9), Is.False, "a new grace from 10.9");
        }
    }
}
