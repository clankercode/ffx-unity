#nullable enable
using System;
using System.Globalization;
using FFXU.Runtime.UI.Battle;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Development-only CLI shortcut (lane B92): <c>--battle-win</c> (or <c>--battle-win=N</c>) wins up to <c>N</c>
    /// active battles (default 1) cleanly through the game's own end-of-battle path
    /// (<see cref="Interop.FfxGame.RequestBattleWin"/>, <c>Native_7034_BtlSetEndForced(2)</c>), never by editing HP.
    /// Waits for each battle to reach active combat (<see cref="BattleView.BattleActive"/> and either an open command
    /// window or a brief settle window) before queueing the win, then waits for the battle to end before counting the
    /// next one. Inactive in release builds (<see cref="BuildFlavor.IsDev"/>).
    /// </summary>
    [DefaultExecutionOrder(120)] // after Ui.LateUpdate (100) refreshes BattleData.Shared
    internal sealed class BattleWinShortcut : MonoBehaviour
    {
        private int _remaining, _won, _battleUpdates;
        private bool _inBattle, _sent;
        private uint _lastUpdate;
        private double _sentAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            int count = ParseCount(GameSettings.Flag("battle-win"), GameSettings.Arg("battle-win"));
            if (count <= 0) return;
            if (RefusalLine(BuildFlavor.IsDev, count) is { } refused)
            {
                // Review B310: say so, so a release check sees the refusal instead of a silent no-op.
                Debug.LogWarning(refused);
                return;
            }
            var go = new GameObject("Battle win shortcut");
            DontDestroyOnLoad(go);
            go.AddComponent<BattleWinShortcut>()._remaining = count;
        }

        /// <summary>
        /// The log line a release build writes when <c>--battle-win</c> is asked for (review B310), or null when the
        /// shortcut may run (a development build) or was not asked for.
        /// </summary>
        internal static string? RefusalLine(bool isDev, int count)
            => isDev || count <= 0 ? null : "ffx battle-win: refused: forced battle wins are for development builds only";

        /// <summary>
        /// Parses <c>--battle-win</c> (1) or <c>--battle-win=N</c> (<c>N</c>, clamped to 0..1000); 0 when absent or invalid.
        /// </summary>
        internal static int ParseCount(bool flag, string? value)
        {
            if (value != null)
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0 ? Math.Min(n, 1000) : 0;
            return flag ? 1 : 0;
        }

        /// <summary>
        /// Asks the core for a forced battle win on behalf of the lua-eval channel's
        /// <c>ffxu.dev.win_battle</c> (lane B530), the way <c>SelfTestInput.RequestBattleWinForSelfTest</c>
        /// does for self-tests: FFXU.Modding must never reference <see cref="Interop.FfxGame.RequestBattleWin"/>
        /// itself (BattleUiTests.BattleWinGateHasNoDirectImportOutsideInteropAndNoCallerInModding). Refused
        /// unless the run asked for the channel (<c>--lua-eval</c>); the dev-build gate in <c>FfxGame</c>
        /// applies on top.
        /// </summary>
        internal static bool RequestBattleWinForEval(GameHost host) =>
            GameSettings.Flag("lua-eval") && host.Game?.RequestBattleWin() == true;

        /// <summary>
        /// The answer prefixes of a forced win (review B545): the game's end-of-battle line and its refusals
        /// ("battle win refused: ..."), so another kind's refusal (a panel's save, a warp) is not taken as this
        /// request's own failure.
        /// </summary>
        internal static readonly string[] WinKinds = { "battle win:", "battle win refused:" };

        /// <summary>Whether an answer from the shared drain (<see cref="RequestAnswers"/>) answers a forced win.</summary>
        internal static bool IsWinAnswer(string answer) =>
            RequestAnswers.ForKind(new[] { answer }, WinKinds).Length > 0;

        private void OnEnable() => RequestAnswers.Add(OnAnswers, WinKinds);

        private void OnDisable() => RequestAnswers.Remove(OnAnswers);

        /// <summary>Lane B545: this shortcut's own answers out of a frame's (the drain hands it only its kind's);
        /// another caller's are left to it.</summary>
        private void OnAnswers(string[] answers)
        {
            foreach (string res in answers)
            {
                Debug.Log($"ffx battle-win: result: {res}");
                if (RequestAnswers.IsRefusal(res))
                    _sent = false;
            }
        }

        private void LateUpdate()
        {
            if (_remaining <= 0) { Destroy(gameObject); return; }
            if (GameHost.Instance is not { Game: { } game, View: { Current: { } s } }) return;
            var data = BattleData.Shared;
            bool inBattle = s.World.Battle;
            if (!inBattle)
            {
                if (_inBattle && _sent)
                {
                    _won++;
                    _remaining--;
                    Debug.Log($"ffx battle-win: battle {_won} ended cleanly at update {s.Update} map {s.World.Map} ({_remaining} left)");
                }
                _inBattle = false;
                _sent = false;
                _battleUpdates = 0;
                return;
            }
            if (!_inBattle)
            {
                _inBattle = true;
                _sent = false;
                _battleUpdates = 0;
                _lastUpdate = s.Update;
            }
            else if (s.Update != _lastUpdate)
            {
                _lastUpdate = s.Update;
                _battleUpdates++;
            }
            if (_sent)
            {
                // Lane B545: the answers come through the shared drain, so the developer panel's request is not
                // drained here, and this one's is not drained by the panel (it used to wait for the panel to close).
                RequestAnswers.Pump(game.RequestResults, Time.frameCount);
                if (!_sent) return;
                // If the battle stayed active for 3 s (e.g. queued right before STATUS reached 1), try once more.
                double now = Time.realtimeSinceStartupAsDouble;
                if (data.Available && data.View.BattleActive && now - _sentAt > 3.0)
                {
                    _sentAt = now;
                    if (game.RequestBattleWin())
                        Debug.Log($"ffx battle-win: retried win request at update {s.Update} map {s.World.Map}");
                }
                return;
            }
            bool active = data.Available ? data.View.BattleActive : true;
            bool settled = s.Menus.BattleWindow != 0 || _battleUpdates >= 45;
            if (!active || !settled) return;
            if (!game.RequestBattleWin()) return;
            _sent = true;
            _sentAt = Time.realtimeSinceStartupAsDouble;
            Debug.Log($"ffx battle-win: requested win ({_won + 1}/{_won + _remaining}) at update {s.Update} map {s.World.Map}");
        }
    }
}
