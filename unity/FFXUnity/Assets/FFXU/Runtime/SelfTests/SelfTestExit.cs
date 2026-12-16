#nullable enable
namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B229 (movie-quit) / B236 (quit-codes): how every self-test, bench and failure path under <c>Runtime/</c>
    /// ends the player. <see cref="Quit"/> records any non-zero <paramref name="exitCode"/> in
    /// <see cref="System.Environment.ExitCode"/> (in built players) and goes through <see cref="Media.MovieView.Quit"/>:
    /// over a movie its decoder is stopped the safe way (a seek in flight lands first, then the decoder is stopped and
    /// the player quits on the next frame) while preserving <paramref name="exitCode"/>, where a raw
    /// <see cref="UnityEngine.Application.Quit"/> over a movie is refused by the movie view's hook and loses any exit
    /// code without a FAIL verdict line. With no <see cref="Media.MovieView"/> instance (before it wakes or after it is
    /// destroyed) or no busy decoder, it quits at once with the same exit code.
    /// <para>An EditMode guard (<c>QuitCodesTests</c>) scans <c>Runtime/**/*.cs</c> and fails on any raw
    /// <see cref="UnityEngine.Application.Quit"/> outside its short allow-list.</para>
    /// </summary>
    internal static class SelfTestExit
    {
        /// <summary>Ends the player with <paramref name="exitCode"/>, over a movie as the game's own Quit does
        /// (<see cref="Media.MovieView.Quit"/>). A non-zero code first writes the run's rates, how fast the player
        /// ran (<see cref="SelfTestRates.LogFailingRun"/>, lane B467).</summary>
        public static void Quit(int exitCode = 0)
        {
#if !UNITY_EDITOR
            if (exitCode != 0) System.Environment.ExitCode = exitCode;
#endif
            if (exitCode != 0) SelfTestRates.LogFailingRun();
            Media.MovieView.Quit(exitCode);
        }
    }
}
