// FFXU (lane B470, audio-volumes): live check that the Music slider and mute reach the music, measured from FFXU's mix.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-audio-volumes --audio --devsave=N [--audio-volumes-seconds=2] [--audio-volumes-cutscene]
    /// [--battle=F,G,N]</c>.
    /// Waits for audible music (the field, or with <c>--audio-volumes-cutscene</c> any music without player control, or
    /// with <c>--battle</c> the battle's music: the battle is asked for once the field has control),
    /// then sets Music full / 0 / muted / full through the Audio page's apply path, both with the Esc menu open
    /// (Settings › Audio; the game is held) and in play, and measures the music bus at FFXU's mix output
    /// (<c>AudioBusLevelHeard</c>, after the player's levels) for each. Logs one <c>ffx audio-volumes:</c> line per
    /// phase (with <c>in=</c>, the music before the player's level, which plays on); passes when Music 0 and muted
    /// are silent (&lt;2% of full) and full comes back (&gt;50% of the first full).
    /// </summary>
    internal sealed class AudioVolumesTest : MonoBehaviour
    {
        private readonly SelfTestProgress _stall = new("AudioVolumes");
        private readonly List<string> _failures = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-audio-volumes"))
                new GameObject("Audio volumes check").AddComponent<AudioVolumesTest>();
        }

        private IEnumerator Start()
        {
            DontDestroyOnLoad(gameObject);
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            if (AudioPolicy.Muted)
            {
                Finish(false, $"the run is muted ({AudioPolicy.Reason}): add --audio");
                yield break;
            }
            float seconds = GameSettings.Float("audio-volumes-seconds", 2f);
            bool cutscene = GameSettings.Flag("audio-volumes-cutscene");
            string? battleArg = GameSettings.Arg("battle");
            var battle = ParseBattle(battleArg);
            if (battleArg != null && battle == null)
            {
                Finish(false, $"--battle={battleArg}: use --battle=FIELD,GROUP,FORMATION");
                yield break;
            }
            bool battleAsked = false;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    Finish(false, "timed out waiting for audible music");
                    yield break;
                }
                if (_stall.Check(now, "audio-volumes wait", 0, SelfTestProgress.BootStallSeconds, "audible music"))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                var host = GameHost.Instance;
                // B470 review: with --battle the battle is asked for once the field has control (the flag alone starts
                // nothing), and the check then waits for the battle's music
                if (battle is { } b && !battleAsked && host != null && host.Started && host.Game is { IsRunning: true } bg
                    && host.View.Current is { World: { PlayerControl: true, Battle: false, MapChange: false, SceneLoading: false } })
                {
                    battleAsked = true;
                    if (!bg.RequestBattle(b.Field, b.Group, b.Formation))
                    {
                        Finish(false, $"the battle {b.Field},{b.Group},{b.Formation} was refused: {bg.LastError}");
                        yield break;
                    }
                    Debug.Log(F("ffx audio-volumes: battle {0},{1},{2} asked for", b.Field, b.Group, b.Formation));
                }
                if (host != null && host.Started && host.Game is { IsRunning: true } g && host.AudioFrames > 0
                    && Ui.Instance?.Pause is { Warm: true }
                    && g.State.AudioBusLevelOut is { Length: > 0 } buses && buses[0] > 0.002 // playing, before the player's level
                    && (battle != null ? host.View.Current is { World: { Battle: true } }
                        : cutscene || host.View.Current is { World: { PlayerControl: true } }))
                    break;
                yield return null;
            }

            var gameHost = GameHost.Instance!;
            var game = gameHost.Game!;
            var pause = Ui.Instance!.Pause!;
            var run = UserSettings.Effective();
            Debug.Log(F("ffx audio-volumes: start map={0} cutscene={1} control={2} music={3:F2} muted={4}",
                game.State.Map, cutscene, gameHost.View.Current?.World?.PlayerControl == true, run.Music, run.MuteMusic));

            // Esc menu on Settings › Audio: the game is held, music plays on (B356); the sliders must still reach it.
            pause.Open(gameHost, game, settings: true);
            pause.Options.SetCategory(OptionsPanel.AudioPage);
            yield return Wait(0.3);
            double full = 0;
            yield return Phase("menu-full", run, 1f, false, seconds, v => full = v);
            double zero = 0, muted = 0, back = 0;
            yield return Phase("menu-music-0", run, 0f, false, seconds, v => zero = v);
            yield return Phase("menu-muted", run, 1f, true, seconds, v => muted = v);
            yield return Phase("menu-full-again", run, 1f, false, seconds, v => back = v);
            Check("menu", full, zero, muted, back);

            // In play: the same, while the game runs (a field room or a cutscene).
            pause.Resume();
            yield return Wait(0.3);
            double pFull = 0, pZero = 0, pMuted = 0, pBack = 0;
            yield return Phase("play-full", run, 1f, false, seconds, v => pFull = v);
            yield return Phase("play-music-0", run, 0f, false, seconds, v => pZero = v);
            yield return Phase("play-muted", run, 1f, true, seconds, v => pMuted = v);
            yield return Phase("play-full-again", run, 1f, false, seconds, v => pBack = v);
            Check("play", pFull, pZero, pMuted, pBack);

            // the player's own settings again (the run copy is never saved)
            OptionsPanel.ApplyAudioForTest(UserSettings.Effective());
            Finish(_failures.Count == 0, _failures.Count == 0
                ? F("menu full={0:F5} 0={1:F5} muted={2:F5} back={3:F5}; play full={4:F5} 0={5:F5} muted={6:F5} back={7:F5}",
                    full, zero, muted, back, pFull, pZero, pMuted, pBack)
                : string.Join("; ", _failures));
        }

        private void Check(string where, double full, double zero, double muted, double back)
        {
            if (full < 0.002) _failures.Add(F("{0}: music at full too quiet to judge ({1:F5})", where, full));
            if (zero > Math.Max(0.0005, 0.02 * full)) _failures.Add(F("{0}: Music 0 still heard ({1:F5} vs full {2:F5})", where, zero, full));
            if (muted > Math.Max(0.0005, 0.02 * full)) _failures.Add(F("{0}: Music muted still heard ({1:F5} vs full {2:F5})", where, muted, full));
            if (back < 0.5 * full) _failures.Add(F("{0}: Music full did not come back ({1:F5} vs {2:F5})", where, back, full));
        }

        private IEnumerator Phase(string name, UserSettings run, float music, bool mute, float seconds, Action<double> result)
        {
            run.Music = music;
            run.MuteMusic = mute;
            OptionsPanel.ApplyAudioForTest(run);
            yield return Wait(0.15); // the 5 ms ramp, a few audio blocks
            var game = GameHost.Instance!.Game!;
            double end = Time.realtimeSinceStartupAsDouble + seconds, sum = 0, max = 0, sumIn = 0;
            double[] other = new double[5];
            int n = 0;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                var buses = game.State.AudioBusLevelHeard;
                if (buses is { Length: > 0 })
                {
                    sum += buses[0];
                    max = Math.Max(max, buses[0]);
                    for (int b = 1; b < Math.Min(5, buses.Length); b++) other[b] = Math.Max(other[b], buses[b]);
                }
                if (game.State.AudioBusLevelOut is { Length: > 0 } before) sumIn += before[0];
                n++;
                yield return null;
            }
            double mean = sum / Math.Max(1, n);
            var holds = game.AudioHolds();
            Debug.Log(F("ffx audio-volumes: phase={0} slider={1:F2} muted={2} n={3} music={4:F5}(max {5:F5}) in={13:F5} ambience(max)={6:F5} "
                + "voice(max)={7:F5} effects(max)={8:F5} out={9:F5} paused={10} levels=[{11}] map={12}",
                name, music, mute, n, mean, max, other[1], other[2], other[3], game.MovieState().output_level,
                AudioPause.Mask, string.Join(",", holds.levels), game.State.Map, sumIn / Math.Max(1, n)));
            result(mean);
        }

        /// <summary><c>--battle=FIELD,GROUP,FORMATION</c>, or null when absent or not three whole numbers ≥ 0.</summary>
        internal static (int Field, int Group, int Formation)? ParseBattle(string? arg)
        {
            if (arg == null) return null;
            string[] p = arg.Split(',');
            if (p.Length != 3) return null;
            var n = new int[3];
            for (int i = 0; i < 3; i++)
                if (!int.TryParse(p[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return null;
            return (n[0], n[1], n[2]);
        }

        private static IEnumerator Wait(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private static string F(string fmt, params object[] args) => string.Format(CultureInfo.InvariantCulture, fmt, args);

        private void Finish(bool pass, string detail)
        {
            Debug.Log($"ffx audio-volumes: {(pass ? "PASS" : "FAIL")}: {detail}");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
