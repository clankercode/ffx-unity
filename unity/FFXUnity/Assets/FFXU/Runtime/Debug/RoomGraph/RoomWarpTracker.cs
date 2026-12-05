// FFXU (lane B66, room-warp): pure warp button state, entrance picker rules, and arrival/stall tracker.
#nullable enable
using System;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>Pure helper rules for the room graph's Warp button and entrance picker.</summary>
    public static class RoomWarpRules
    {
        /// <summary>
        /// Entrances shown in the details card picker: non-empty only when the exits data knows more
        /// than one entrance for <paramref name="room"/>; otherwise no picker is shown and warp uses 0.
        /// </summary>
        public static int[] PickerEntrances(RoomNode? room)
        {
            if (room == null || room.Entrances == null || room.Entrances.Length <= 1)
                return Array.Empty<int>();
            return room.Entrances;
        }

        /// <summary>Default entrance for <paramref name="room"/> (0 when single/none or 0 is present).</summary>
        public static int DefaultEntrance(RoomNode? room)
        {
            var picker = PickerEntrances(room);
            if (picker.Length == 0) return 0;
            return Array.IndexOf(picker, 0) >= 0 ? 0 : picker[0];
        }

        /// <summary>True when the native pre-check did not return a refusal reason.</summary>
        public static bool CanWarp(string? refusal) => string.IsNullOrEmpty(refusal);
    }

    /// <summary>Lifecycle state of a room-warp follow-up.</summary>
    public enum RoomWarpStatus
    {
        Idle = 0,
        Pending = 1,
        Arrived = 2,
        Failed = 3,
    }

    /// <summary>Minimal game state fed into <see cref="RoomWarpTracker.Tick"/> each frame.</summary>
    public readonly struct RoomWarpSample
    {
        public readonly uint Update;
        public readonly int Map;
        public readonly uint EventFrame;
        public readonly bool PlayerControl;
        public readonly bool MapChange;
        public readonly bool SceneLoading;
        public readonly bool Battle;
        public readonly string? HostError;
        public readonly string? NativeError;

        public RoomWarpSample(
            uint update,
            int map,
            uint eventFrame,
            bool playerControl,
            bool mapChange,
            bool sceneLoading,
            bool battle,
            string? hostError = null,
            string? nativeError = null)
        {
            Update = update;
            Map = map;
            EventFrame = eventFrame;
            PlayerControl = playerControl;
            MapChange = mapChange;
            SceneLoading = sceneLoading;
            Battle = battle;
            HostError = hostError;
            NativeError = nativeError;
        }
    }

    /// <summary>
    /// Tracks a queued room warp until the game lands in the target room with leader control, or fails
    /// immediately on native refusal, host error, 5 s without game updates, 10 s without reaching the
    /// target room, or 5 s in the loaded target room without player control.
    /// </summary>
    public sealed class RoomWarpTracker
    {
        public const double ArrivalLimitSeconds = 10.0;
        public const double StallSeconds = 5.0;
        public const double ControlLimitSeconds = 5.0;
        /// <summary>How long the leader must hold control in a third room (neither the start nor the target) before
        /// the warp counts as redirected by the room's own script (Omega Ruins 258 moves on to 271 at once).</summary>
        public const double RedirectSettleSeconds = 1.0;

        public RoomWarpStatus Status { get; private set; } = RoomWarpStatus.Idle;
        public int TargetMap { get; private set; } = -1;
        public int Entrance { get; private set; }
        public string TargetName { get; private set; } = "";
        public int FromMap { get; private set; } = -1;
        public string Message { get; private set; } = "";
        /// <summary>The room the target's script moved the party on to, or -1 (lane B66's review).</summary>
        public int RedirectedTo { get; private set; } = -1;
        public double ElapsedSeconds { get; private set; }

        private double _startedAt;
        private uint _startEventFrame;
        private uint _lastUpdate;
        private double _lastUpdateAt;
        private bool _sawTransition;
        private double _arrivedAt = -1.0;
        private int _otherMap = -1;
        private double _otherSince = -1.0;

        public void Start(
            int targetMap,
            int entrance,
            string targetName,
            int fromMap,
            uint startUpdate,
            uint startEventFrame,
            double nowSeconds)
        {
            TargetMap = targetMap;
            Entrance = entrance;
            TargetName = string.IsNullOrEmpty(targetName) ? $"Map {targetMap}" : targetName;
            FromMap = fromMap;
            _startedAt = nowSeconds;
            _startEventFrame = startEventFrame;
            _lastUpdate = startUpdate;
            _lastUpdateAt = nowSeconds;
            _sawTransition = false;
            _arrivedAt = -1.0;
            _otherMap = -1;
            _otherSince = -1.0;
            RedirectedTo = -1;
            ElapsedSeconds = 0.0;
            Message = $"Warping to #{TargetMap} {TargetName} (entrance {Entrance})…";
            Status = RoomWarpStatus.Pending;
        }

        public void Reset()
        {
            Status = RoomWarpStatus.Idle;
            TargetMap = -1;
            Entrance = 0;
            TargetName = "";
            FromMap = -1;
            Message = "";
            ElapsedSeconds = 0.0;
            _sawTransition = false;
            _arrivedAt = -1.0;
            _otherMap = -1;
            _otherSince = -1.0;
            RedirectedTo = -1;
        }

        public RoomWarpStatus Tick(in RoomWarpSample sample, double nowSeconds)
        {
            if (Status != RoomWarpStatus.Pending) return Status;
            ElapsedSeconds = Math.Max(0.0, nowSeconds - _startedAt);

            if (!string.IsNullOrEmpty(sample.HostError))
                return Fail($"Warp to #{TargetMap} {TargetName} failed: {sample.HostError}");

            if (!string.IsNullOrEmpty(sample.NativeError))
                return Fail($"Warp to #{TargetMap} {TargetName} refused: {sample.NativeError}");

            if (sample.Update != _lastUpdate)
            {
                _lastUpdate = sample.Update;
                _lastUpdateAt = nowSeconds;
            }
            else if (nowSeconds - _lastUpdateAt >= StallSeconds)
            {
                return Fail($"Warp to #{TargetMap} {TargetName} stalled: no game update for {StallSeconds:F0} s (update {_lastUpdate}, room {sample.Map}).");
            }

            if (sample.MapChange || sample.SceneLoading || sample.Map != FromMap || sample.EventFrame < _startEventFrame)
                _sawTransition = true;

            bool inTargetLoaded = sample.Map == TargetMap
                && !sample.MapChange
                && !sample.SceneLoading
                && (TargetMap != FromMap || _sawTransition);

            if (inTargetLoaded)
            {
                if (_arrivedAt < 0.0) _arrivedAt = nowSeconds;

                if (sample.PlayerControl && !sample.Battle)
                {
                    Status = RoomWarpStatus.Arrived;
                    Message = $"Warped to #{TargetMap} {TargetName} (entrance {Entrance}) in {ElapsedSeconds:F1} s.";
                    return Status;
                }

                if (nowSeconds - _arrivedAt >= ControlLimitSeconds)
                {
                    string why = sample.Battle
                        ? "entered a battle instead of field control"
                        : "leader did not regain control (event or dialog holding control)";
                    return Fail($"Warp to #{TargetMap} {TargetName} stalled after {ControlLimitSeconds:F0} s in room {sample.Map}: {why}.");
                }

                return Status;
            }

            // Room left target again (e.g. an entry script immediately bounced elsewhere): clear arrived stamp.
            _arrivedAt = -1.0;

            // A third room, loaded, with the leader in control for a moment: the target's own script moved the party on.
            bool inOtherSettled = _sawTransition && sample.Map != TargetMap && sample.Map != FromMap
                && !sample.MapChange && !sample.SceneLoading && sample.PlayerControl && !sample.Battle;
            if (!inOtherSettled || sample.Map != _otherMap)
            {
                _otherMap = inOtherSettled ? sample.Map : -1;
                _otherSince = inOtherSettled ? nowSeconds : -1.0;
            }
            else if (nowSeconds - _otherSince >= RedirectSettleSeconds)
            {
                RedirectedTo = sample.Map;
                Status = RoomWarpStatus.Arrived;
                Message = $"Warped to #{TargetMap} {TargetName}; its script moved on to #{sample.Map} (in {ElapsedSeconds:F1} s).";
                return Status;
            }

            if (nowSeconds - _startedAt >= ArrivalLimitSeconds)
            {
                string why;
                if (!_sawTransition)
                    why = $"room never changed from {FromMap} (jump never started)";
                else if (sample.Map == TargetMap)
                    why = $"room {TargetMap} did not finish loading (mapChange={sample.MapChange}, sceneLoading={sample.SceneLoading})";
                else
                    why = $"room is {sample.Map}, not {TargetMap} (mapChange={sample.MapChange}, sceneLoading={sample.SceneLoading})";
                return Fail($"Warp to #{TargetMap} {TargetName} stalled after {ArrivalLimitSeconds:F0} s: {why}.");
            }

            return Status;
        }

        private RoomWarpStatus Fail(string message)
        {
            Status = RoomWarpStatus.Failed;
            Message = message;
            return Status;
        }
    }
}
