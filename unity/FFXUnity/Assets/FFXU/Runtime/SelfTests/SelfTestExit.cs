#nullable enable
namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B229 (movie-quit): how a self-test ends the player. <see cref="Quit"/> goes through
    /// <see cref="Media.MovieView.Quit"/>: over a movie its decoder is stopped the safe way (a seek in flight lands
    /// first, then the decoder is stopped and the player quits on the next frame), where a raw
    /// <see cref="UnityEngine.Application.Quit"/> while a seek was in flight left the player spinning in its own teardown
    /// (lane B226: 6 of 7 runs). With no movie it is that call, at once, with the same exit code. A self-test that loads
    /// a save or a room where a movie may play ends with it; one that cannot meet a movie (stills, benchmarks, editor
    /// tools) may keep <see cref="UnityEngine.Application.Quit"/>.
    /// </summary>
    internal static class SelfTestExit
    {
        /// <summary>Ends the player with <paramref name="exitCode"/>, over a movie as the game's own Quit does
        /// (<see cref="Media.MovieView.Quit"/>).</summary>
        public static void Quit(int exitCode = 0) => Media.MovieView.Quit(exitCode);
    }
}
