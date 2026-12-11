#nullable enable
namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B229 (movie-quit): how a self-test ends the player. <see cref="Quit"/> goes through
    /// <see cref="Media.MovieView.Quit"/>: over a movie its decoder is stopped the safe way (a seek in flight lands
    /// first, then the decoder is stopped and the player quits on the next frame), where a raw
    /// <see cref="UnityEngine.Application.Quit"/> while a seek was in flight left the player spinning in its own teardown
    /// (lane B226: 6 of 7 runs). With no movie it is that call, at once, with the same exit code.
    /// <para>A self-test that can run over a movie ends with it: those that play or guard movies and cutscenes
    /// (<c>selftest-movie</c>, <c>-movie-close</c>, <c>-movie-fg</c>, <c>-movie-modes</c>, <c>-cutscene-skip</c>,
    /// <c>-cutscene-smooth</c>, <c>-camera-cutscene</c>, <c>-skip-fmv</c>, <c>-f11-fill</c>, <c>-aspects</c>), those that
    /// load a save and run it until a movie of the save may have played (<c>-load-anywhere</c>, <c>-load-hold</c>,
    /// <c>-game-stop</c>, <c>-title-reload</c>, <c>-resume-control</c>, <c>-focus-audio</c>, <c>-background</c>,
    /// <c>-live-look</c>, <c>-pose</c>, <c>-ops-cameras</c>, <c>-cloister</c>, <c>-sphere-grid</c>, <c>-tutorial</c>,
    /// <c>-name-entry</c>, <c>-button-prompt</c>, <c>-follow-smooth</c>, <c>-battle-ux</c>, <c>-damage-numbers</c>,
    /// <c>-multipart</c>, <c>-look</c>), the benches (<c>--bench</c>) and the stall watchdog's planted stall. The rest keep
    /// <see cref="UnityEngine.Application.Quit"/>: a raw quit over a movie is refused by the movie view's hook and begun
    /// again the safe way, and its exit code follows the run's verdict lines (<see cref="Media.MovieView.OutsideExitCode"/>).</para>
    /// </summary>
    internal static class SelfTestExit
    {
        /// <summary>Ends the player with <paramref name="exitCode"/>, over a movie as the game's own Quit does
        /// (<see cref="Media.MovieView.Quit"/>).</summary>
        public static void Quit(int exitCode = 0) => Media.MovieView.Quit(exitCode);
    }
}
