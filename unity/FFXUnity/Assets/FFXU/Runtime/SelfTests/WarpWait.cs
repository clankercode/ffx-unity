// FFXU (lane B309, warp-settle): one allocation-free settled rule for self-test warps.
#nullable enable
using System;
using System.Collections;
using FFXU.Api;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B309: decides whether a room reached by <c>RequestMapJump</c> has settled.
    /// <para>By default ("room shown") a warped room is ready once the snapshot is on the target map, no map change or
    /// map load is in flight, <see cref="StateView3D.MapLevel"/> matches <see cref="World.Level"/>, and the loading
    /// cover is gone — whether or not the player has control (rooms that open in a cutscene never grant control).</para>
    /// <para>Tests that walk, talk, or open menus pass <c>requireControl: true</c> to also require
    /// <see cref="World.PlayerControl"/>.</para>
    /// </summary>
    internal static class WarpWait
    {
        /// <summary>
        /// Pure, allocation-free check against a plain snapshot, the view's loaded level, and whether a loading cover
        /// is currently up.
        /// </summary>
        internal static bool IsReady(
            Snapshot? snapshot,
            int targetMap,
            string? viewMapLevel,
            bool coverUp,
            bool requireControl = false)
        {
            if (snapshot == null || coverUp) return false;
            var world = snapshot.World;
            if (world == null) return false;
            if (world.Map != targetMap) return false;
            if (world.MapChange || world.MapLoading) return false;
            string level = world.Level;
            if (string.IsNullOrEmpty(level)) return false;
            if (!string.Equals(viewMapLevel, level, StringComparison.Ordinal)) return false;
            if (requireControl && !world.PlayerControl) return false;
            return true;
        }

        /// <summary>
        /// B309 review: how long a look-only wait gives a shown room to hand the player control before it goes on
        /// without (rooms that open in a cutscene). Rooms that do give control are waited for exactly as before.
        /// </summary>
        internal const double ControlGrace = 5.0;

        /// <summary>
        /// B309 review: "control, or the room shown this long without it". Look-only tests used to wait for control;
        /// waiting only for "room shown" took their pictures during the room's opening fade wherever control does come.
        /// One per wait (allocated once, not per frame).
        /// </summary>
        internal sealed class ControlOrGrace
        {
            private readonly double _grace;
            private double _shownSince = -1;

            internal ControlOrGrace(double grace = ControlGrace) { _grace = grace; }

            /// <summary>Starts the clock again (a new warp).</summary>
            internal void Reset() => _shownSince = -1;

            /// <summary>Pure: <paramref name="shown"/> is <see cref="IsReady(Snapshot?, int, string?, bool, bool)"/> in
            /// room-shown mode; the grace counts only while the room stays shown.</summary>
            internal bool Step(bool shown, bool control, double now)
            {
                if (!shown) { _shownSince = -1; return false; }
                if (control) return true;
                if (_shownSince < 0) _shownSince = now;
                return now - _shownSince >= _grace;
            }

            /// <summary>Live: <paramref name="host"/>'s room <paramref name="targetMap"/> is shown and has control, or
            /// has been shown for the grace without it.</summary>
            internal bool Step(GameHost? host, int targetMap, double now) =>
                Step(IsReady(host, targetMap), host?.View.Current?.World.PlayerControl == true, now);
        }

        /// <summary>
        /// Lane B588: a room's holds are over: no loading cover or load hold, no foliage reveal hold
        /// (<see cref="Looks.Foliage.FoliageRuntime.RevealHolding"/>), and the game is not paused. The game hands the
        /// player control before these end, so a scripted stick or tap sent on control alone can fall on a held game.
        /// </summary>
        internal static bool HoldsClear(GameHost? host) =>
            host?.Game is { IsPaused: false } && !CoverUp && Looks.Foliage.FoliageRuntime.Instance is not { RevealHolding: true };

        /// <summary>Lane B588: game updates the holds must stay clear across before scripted input counts as live.</summary>
        internal const int RunningUpdates = 3;

        /// <summary>
        /// Lane B588: "the game runs": <see cref="HoldsClear"/> held while the game's update count advanced by
        /// <see cref="RunningUpdates"/>. A hold coming back starts the count again. One per wait.
        /// </summary>
        internal sealed class GameRunning
        {
            private long _from = -1;

            /// <summary>Pure: <paramref name="clear"/> is <see cref="HoldsClear"/>, <paramref name="update"/> the
            /// snapshot's update count.</summary>
            internal bool Step(bool clear, long update)
            {
                if (!clear) { _from = -1; return false; }
                // review (B588): a load sets the game's update count back; count from there, not from before it
                if (_from < 0 || update < _from) _from = update;
                return update - _from >= RunningUpdates;
            }

            /// <summary>Live on <paramref name="host"/>.</summary>
            internal bool Step(GameHost? host) => Step(HoldsClear(host), (long)(host?.View.Current?.Update ?? 0u));
        }

        /// <summary>
        /// Lane B588: yields until <see cref="GameRunning"/> says the game runs, or <paramref name="capSeconds"/> of wall
        /// clock pass. For self-test walkers that steer the stick right after control: a stick sent while a room hold
        /// stops the game moves no one. On the cap <paramref name="onCap"/> gets what still held the game; it is not
        /// optional, so a caller must fail (or skip its walk loudly) instead of walking on as if the game ran.
        /// </summary>
        internal static IEnumerator UntilGameRunning(GameHost? host, Action<string> onCap, double capSeconds = 20)
        {
            var running = new GameRunning();
            double until = UnityEngine.Time.realtimeSinceStartupAsDouble + capSeconds;
            while (!running.Step(host))
            {
                if (UnityEngine.Time.realtimeSinceStartupAsDouble >= until)
                {
                    string why = "the game did not run for " + RunningUpdates + " updates within "
                        + capSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s (" + HoldsReason(host) + ")";
                    UnityEngine.Debug.LogWarning("ffxu warp-wait: " + why);
                    onCap(why);
                    yield break;
                }
                yield return null;
            }
        }

        /// <summary>Lane B588: which hold <see cref="HoldsClear"/> saw, for a capped wait's failure line.</summary>
        internal static string HoldsReason(GameHost? host)
        {
            if (host?.Game is not { } game) return "no game";
            if (game.IsPaused) return "paused";
            if (CoverUp) return "loading cover or load hold up";
            if (Looks.Foliage.FoliageRuntime.Instance is { RevealHolding: true }) return "foliage reveal hold";
            return "holds clear but the update count did not advance";
        }

        /// <summary>True while any loading cover or room-load hold is up.</summary>
        internal static bool CoverUp =>
            Saves.LoadCover.Rule.Active
            || Setup.LoadingScreen.Instance is { Shown: true }
            || StateView3D.Instance is { LoadHolding: true };

        /// <summary>
        /// Live check against <paramref name="host"/>, <see cref="StateView3D.Instance"/>, and the active loading
        /// cover. Allocation-free per frame.
        /// </summary>
        internal static bool IsReady(GameHost? host, int targetMap, bool requireControl = false)
        {
            if (host == null) return false;
            var world = StateView3D.Instance;
            return IsReady(host.View.Current, targetMap, world?.MapLevel, CoverUp, requireControl);
        }

        /// <summary>
        /// Live check for any non-title room being shown (e.g. after loading a save before a warp). Allocation-free per
        /// frame.
        /// </summary>
        internal static bool AnyRoomShown(GameHost? host, bool requireControl = false)
        {
            if (host?.View.Current is not { } snapshot) return false;
            var world = snapshot.World;
            if (world == null || world.Map == 0 || SelfTestProgress.IsTitleOrOpeningMap(world.Map)) return false;
            if (world.Level.Contains("/titl/")) return false;
            return IsReady(snapshot, world.Map, StateView3D.Instance?.MapLevel, CoverUp, requireControl);
        }
    }
}
