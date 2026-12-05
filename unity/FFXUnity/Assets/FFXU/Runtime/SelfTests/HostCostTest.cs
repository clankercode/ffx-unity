// FFXU (lane N3, host-cost): where the game's main thread spends a frame, per scene and speed.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-host-cost=PLAN</c> (implies <c>--host-cost</c>): one measurement per entry of PLAN, each
    /// <c>save[b]@speed</c> (<c>1@1,15@1,7b@1,7b@4</c>), for <c>--host-cost-seconds=6</c> each. A save other than the one
    /// loaded is loaded first and left to settle; <c>b</c> measures in a fresh battle (<c>--host-cost-battle=3,0,0</c>,
    /// which the game's auto-battle fights). Per entry it logs the host's timing (<c>ffxu_timing</c>: updates and
    /// update_ms) with its per-update spread (p95, from one window per drawn frame), the game's ticks per update, and
    /// where the main thread spent each frame (<c>ffxu_host_cost</c>: frame, animate, update, render, flip, the time
    /// outside the frame, the main thread's CPU and <c>Sg_CanSpeedUp</c>'s answers). The host's sampler writes each
    /// entry's samples under the run's data folder (<c>host-cost/samples.ENTRY.*</c>). A scene that never settles fails
    /// within the timeout.
    /// </summary>
    internal sealed class HostCostTest : MonoBehaviour
    {
        private string _plan = "";
        private bool _started;
        private double _lastInput;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-host-cost") is not { Length: > 0 } plan || GameHost.Instance == null) return;
            new GameObject("Host cost check").AddComponent<HostCostTest>()._plan = plan;
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private static bool Settled(GameHost host) => host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private static IEnumerator Wait(double seconds, Action? each = null)
        {
            for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < seconds;)
            {
                each?.Invoke();
                yield return null;
            }
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            var game = host.Game!;
            if (game.HostCost() is not { Length: > 0 })
            {
                Finish(false, "the native side reports nothing: the plug-in lacks ffxu_host_cost or FFXU_HOST_COST was not set");
                yield break;
            }
            while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl)) yield return null;
            if (Late()) { Finish(false, "the first save never settled"); yield break; }
            foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = GameSettings.Int("host-cost-fps", 120);
            float seconds = GameSettings.Int("host-cost-seconds", 6);
            int loaded = GameSettings.Int("devsave", 0);
            var summary = new StringBuilder();
            foreach (var entry in _plan.Split(','))
            {
                var p = entry.Split('@');
                bool battle = p[0].EndsWith("b", StringComparison.Ordinal);
                if (p.Length != 2 || !int.TryParse(p[0].TrimEnd('b'), out int save)
                    || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double speed))
                {
                    Finish(false, $"--selftest-host-cost: '{entry}' is not save[b]@speed");
                    yield break;
                }
                game.SetSpeed(1);
                if (save != loaded || (!battle && host.View.Current is { World: { Battle: true } }))
                {
                    if (!game.RequestDevSave(save)) { Finish(false, $"developer save {save} was refused: {game.LastError}"); yield break; }
                    loaded = save;
                    yield return Wait(1);
                    while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl && !host.View.Current.World.Battle)) yield return null;
                    if (Late()) { Finish(false, $"developer save {save} never settled"); yield break; }
                    yield return Wait(1);
                }
                if (battle && host.View.Current is { World: { Battle: false } })
                {
                    var b = (GameSettings.Arg("host-cost-battle") ?? "3,0,0").Split(',');
                    if (b.Length != 3 || !int.TryParse(b[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int field)
                        || !int.TryParse(b[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int group)
                        || !int.TryParse(b[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int formation))
                    {
                        Finish(false, "--host-cost-battle: '" + string.Join(",", b) + "' is not FIELD,GROUP,FORMATION");
                        yield break;
                    }
                    if (!game.RequestBattle(field, group, formation)) { Finish(false, "the battle was refused: " + game.LastError); yield break; }
                    while (!Late() && !(host.View.Current is { } w && w.World.Battle && StateView3D.Instance?.MapLevel == w.World.Level
                        && StateView3D.Instance.ModelsPending == 0)) yield return null;
                    if (Late()) { Finish(false, "the battle never started"); yield break; }
                    yield return Wait(1.2, () => Fight(host));
                }
                game.SetSpeed(speed);
                yield return Wait(.75, () => Fight(host));
                string name = FormattableString.Invariant($"save{save}{(battle ? "b" : "")}-x{speed:0.##}");
                var measured = new List<string>();
                yield return Measure(host, name, seconds, measured);
                string line = measured.Count > 0 ? measured[0] : "";
                if (line.Length == 0) { Finish(false, name + ": nothing measured"); yield break; }
                Debug.Log("ffx selftest host-cost: " + line);
                summary.Append(line).Append(" | ");
            }
            game.SetSpeed(1);
            Finish(true, summary.ToString());
        }

        /// <summary>In a battle, the game's auto-battle fights it.</summary>
        private void Fight(GameHost host)
        {
            if (host.View.Current is not { } s || !s.World.Battle) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastInput < .55) return;
            _lastInput = now;
            if (!s.Boosters.AutoBattle) host.Tap(0x3e); // F4
            else if (s.Menus.BattleCursor >= 0) host.Tap(0x1c);
        }

        private IEnumerator Measure(GameHost host, string name, float seconds, List<string> result)
        {
            var game = host.Game!;
            game.Timing();
            game.HostCost();
            double ticksFrom = LastTicks(game);
            long updateFrom = host.View.Current?.Update ?? 0;
            var updateMs = new List<double>();
            double updates = 0, updateSum = 0, start = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - start < seconds)
            {
                Fight(host);
                yield return null;
                if (game.Timing() is { } window && Field(window, "updates") is double n && n > 0)
                {
                    // a window of one drawn frame: its mean is one update's cost when one ran
                    if (Field(window, "update_ms") is double cost)
                    {
                        if (n == 1) updateMs.Add(cost);
                        updateSum += cost * n;
                    }
                    updates += n;
                }
            }
            double elapsed = Time.realtimeSinceStartupAsDouble - start;
            string cost2 = game.HostCost(name);
            double ticks = LastTicks(game) - ticksFrom;
            long drawnUpdates = (host.View.Current?.Update ?? 0) - updateFrom;
            updateMs.Sort();
            double p95 = updateMs.Count > 0 ? updateMs[Math.Min(updateMs.Count - 1, (int)(updateMs.Count * .95))] : 0;
            result.Add(FormattableString.Invariant(
                $"{name}: {elapsed:F2} s, {updates:F0} updates ({updates / elapsed:F1}/s, snapshots {drawnUpdates}), update_ms mean {(updates > 0 ? updateSum / updates : 0):F1} p95 {p95:F1} (of {updateMs.Count} single-update windows), {ticks:F0} ticks ({ticks / elapsed:F1}/s, {(updates > 0 ? ticks / updates : 0):F2} per update), speed asked {game.Speed:0.##} running {game.RunningSpeed:0.##}; {cost2}"));
        }

        private static double LastTicks(Interop.FfxGame game)
        {
            var t = game.State.SnapshotTicks;
            return t is { Length: > 0 } ? t[t.Length - 1] : 0;
        }

        /// <summary>The number after <paramref name="key"/> in a <c>key value</c> line (null when absent).</summary>
        internal static double? Field(string line, string key)
        {
            int at = (" " + line).IndexOf(" " + key + " ", StringComparison.Ordinal);
            if (at < 0) return null;
            at += key.Length + 1;
            int end = line.IndexOf(' ', at);
            return double.TryParse(end < 0 ? line.Substring(at) : line.Substring(at, end - at), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
        }

        private static void Finish(bool pass, string why)
        {
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (host-cost: {why})");
            Application.Quit(pass ? 0 : 1);
        }
    }
}
