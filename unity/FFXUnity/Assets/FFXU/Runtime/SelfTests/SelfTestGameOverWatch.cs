#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B565 (selftest-gameover: shared): one watch for every self-test run, so a battle self-test that loses
    /// FAILs at once with the battle named, and a new one gets that without a hand edit. Installed for any
    /// <c>--selftest</c> / <c>--selftest-...</c> / <c>--selftest=...</c> run (<see cref="SelfTestInput.SelfTestRun"/>),
    /// not for one flag. A planted wipe (<c>--selftest-wipe</c>) asks the game to end the active battle as the party
    /// falling, again until that battle's flag drops: the lose is refused while the battle is still opening
    /// (status is not 1), and a scripted tutorial can sit there for the whole run. This same watch then FAILs.
    /// A story loss that never sets load code 11 stays null, as <see cref="SelfTestGameOver.Watch"/> already decides.
    /// </summary>
    [DefaultExecutionOrder(50)]
    internal sealed class SelfTestGameOverWatch : MonoBehaviour
    {
        private const int SettleFrames = 45;
        private const int RetryEvery = 20;

        private SelfTestGameOver.Watch _watch;
        private bool _inBattle;
        private int _battleFrames;
        private bool _quit;
        private string _battle = "unnamed";
        private string _save = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!SelfTestInput.SelfTestRun(Environment.GetCommandLineArgs())) return;
            new GameObject("Self-test game over").AddComponent<SelfTestGameOverWatch>();
        }

        private void Start()
        {
            _save = GameSettings.Arg("devsave") ?? "";
            string? named = GameSettings.Arg("battle");
            if (!string.IsNullOrEmpty(named)) _battle = named;
        }

        private void Update()
        {
            if (_quit) return;
            var host = GameHost.Instance;
            var game = host != null ? host.Game : null;
            var s = host != null && host.View != null ? host.View.Current : null;
            if (game == null || s == null) return;

            bool battle = s.World.Battle;
            if (battle && !_inBattle)
            {
                _watch.Reset();
                _battleFrames = 0;
                if (string.IsNullOrEmpty(GameSettings.Arg("battle")))
                {
                    string last = FFXU.Interop.FfxGame.LastRequestedBattle;
                    _battle = string.IsNullOrEmpty(last) ? "unnamed" : last;
                }
            }
            _inBattle = battle;
            _watch.Note(battle, game.LoadAvailability);
            if (_watch.Line(battle, game.LoadAvailability, s.World.Map, _battle, _save) is { } lost)
            {
                _quit = true;
                Debug.Log("ffx selftest: FAIL (" + lost + ")");
                SelfTestExit.Quit(1);
                return;
            }
            if (!battle || !GameSettings.Flag("selftest-wipe")) return;
            _battleFrames++;
            if (_battleFrames < SettleFrames) return;
            if ((_battleFrames - SettleFrames) % RetryEvery != 0) return;
            game.RequestBattleLose();
        }
    }
}
