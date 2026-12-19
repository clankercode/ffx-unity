#nullable enable
using System;
using System.Collections;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B565: <c>--selftest-gameover --devsave=N [--battle=F,G,N]</c>. Asks for the battle (Besaid's ordinary
    /// <c>3,0,0</c> when none is named: <c>8,0,4</c> is Yuna's scripted summon tutorial and never reaches an active
    /// battle, so a planted win or loss is refused for the whole run), then wins it through the game's own end path
    /// and PASSes once the battle flag drops. The win is asked again while the battle is still opening: a queued
    /// win returns before the battle is active, and that ask writes nothing. With <c>--selftest-wipe</c> it does not
    /// win: the shared watch plants the party-fell end and FAILs, naming the battle. This check only fails itself
    /// if that never happens.
    /// </summary>
    [DefaultExecutionOrder(1114)]
    internal sealed class GameOverSelfTest : MonoBehaviour
    {
        private readonly SelfTestProgress _stall = new("GameOver");
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-gameover"))
                new GameObject("Game over self-test").AddComponent<GameOverSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 90);
            string battle = GameSettings.Arg("battle") ?? "3,0,0";
            bool wipe = GameSettings.Flag("selftest-wipe");
            yield return WaitFor(deadline, s => s.World.PlayerControl && !s.World.MapChange
                && s.World.Level.StartsWith("/map/", StringComparison.Ordinal), "the field with control",
                SelfTestProgress.BootStallSeconds);
            if (_finished) yield break;
            var host = GameHost.Instance;
            var game = host != null ? host.Game : null;
            if (game == null) { Finish(false, "no game"); yield break; }
            var p = battle.Split(',');
            if (p.Length != 3 || !int.TryParse(p[0], out int f) || !int.TryParse(p[1], out int g) || !int.TryParse(p[2], out int n)
                || !game.RequestBattle(f, g, n))
            {
                Finish(false, "the battle " + battle + " was refused: " + game.LastError);
                yield break;
            }
            yield return WaitFor(deadline, s => s.World.Battle, "the battle " + battle, 30);
            if (_finished) yield break;
            if (wipe)
            {
                yield return WaitFor(deadline, _ => false, "the shared watch to fail the planted loss", 90);
                if (!_finished) Finish(false, "the planted wipe never failed the run");
                yield break;
            }
            yield return WinUntilLeft(deadline, game);
            if (_finished) yield break;
            Finish(true, "battle " + battle + " won and left");
        }

        // A queued win returns before the battle is active, and that ask writes nothing. Ask again until the flag drops.
        private IEnumerator WinUntilLeft(double deadline, FFXU.Interop.FfxGame game)
        {
            double nextAsk = 0;
            while (!_finished)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "the battle to end never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, "the game failed: " + error); yield break; }
                if (GameHost.Instance?.View.Current is { } s)
                {
                    if (_stall.Check(now, "the battle to end", s.Update, 60, "the battle to end"))
                    { Finish(false, _stall.Message); yield break; }
                    if (!s.World.Battle) yield break;
                    if (now >= nextAsk)
                    {
                        nextAsk = now + 0.35;
                        if (!game.RequestBattleWin())
                        { Finish(false, "the win was refused: " + game.LastError); yield break; }
                    }
                }
                yield return null;
            }
        }

        private IEnumerator WaitFor(double deadline, Func<Api.Snapshot, bool> ready, string what, double stallSeconds)
        {
            while (!_finished)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, what + " never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, "the game failed: " + error); yield break; }
                if (GameHost.Instance?.View.Current is { } s)
                {
                    if (_stall.Check(now, what, s.Update, stallSeconds, what))
                    { Finish(false, _stall.Message); yield break; }
                    if (ready(s)) yield break;
                }
                yield return null;
            }
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log("ffx selftest: " + (pass ? "PASS" : "FAIL") + " (" + detail + ")");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
