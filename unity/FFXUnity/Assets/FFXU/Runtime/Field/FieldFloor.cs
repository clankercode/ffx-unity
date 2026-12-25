// FFXU (lane mp-fiends-host): the walkable floor (WalkMeshFloor) of the room the player is in, for ffxu.field.floor and
// its like. Read on a worker when it is first asked for in a room, so a game whose mods never ask pays nothing; kept
// through a battle in that room. The parts a room's scripts open and close follow the game once an update.
#nullable enable
using System;
using System.Threading.Tasks;
using FFXU.Interop;
using FFXU.Runtime.RoomMap;
using UnityEngine;

namespace FFXU.Runtime.Field
{
    internal sealed class FieldFloor
    {
        /// <summary>Where the floors come from: the game, or a test.</summary>
        internal interface ISource
        {
            /// <summary>Reads a room's floor off the main thread; null for a room without a walk mesh.</summary>
            Task<WalkMeshFloor?> Read(string level, int map);
            /// <summary>What the walk mesh's switch kinds stand for now; false when it is not known.</summary>
            bool Kinds(uint[] into);
        }

        /// <summary>A room whose read gave nothing is asked again after this long, not on every call.</summary>
        internal const double RetrySeconds = 5;
        public const string NoRoom = "no field room", Loading = "the room is loading", Reading = "the room's floor is not read yet";

        private string _level = "";
        private int _map = int.MinValue;
        private Task<WalkMeshFloor?>? _task;
        private WalkMeshFloor? _floor;
        private double _again;
        private readonly uint[] _kinds = new uint[WalkMesh.SwitchKinds];
        private long _kindsAt = -1;

        /// <summary>The floor of a room at the game's <paramref name="update"/>, or null while it is read.</summary>
        internal WalkMeshFloor? At(string level, int map, uint update, double seconds, ISource source)
        {
            if (map != _map || !string.Equals(level, _level, StringComparison.Ordinal))
            {
                _level = level;
                _map = map;
                _floor = null;
                _kindsAt = -1;
                _again = 0;
                _task = null; // a read of the room before this one ends unheard
            }
            if (_floor == null)
            {
                if (_task == null)
                {
                    if (seconds < _again) return null;
                    _task = source.Read(level, map);
                }
                if (!_task.IsCompleted) return null;
                _floor = _task.Status == TaskStatus.RanToCompletion ? _task.Result : null;
                _task = null;
                if (_floor == null) { _again = seconds + RetrySeconds; return null; }
            }
            if (_floor.HasSwitches && _kindsAt != update)
            {
                _kindsAt = update;
                if (source.Kinds(_kinds)) _floor.SetKinds(_kinds);
            }
            return _floor;
        }

        // ---- the game's --------------------------------------------------------------------------------------------

        private static readonly FieldFloor Shared = new FieldFloor();
        private static readonly GameSource Source = new GameSource();
        /// <summary>For the tests: the room's floor, or null with the reason.</summary>
        internal static Func<(WalkMeshFloor? Floor, string Why)>? ForTest;

        /// <summary>The floor of the room the player is in, or null and why. Main thread only.</summary>
        public static WalkMeshFloor? Now(out string why)
        {
            if (ForTest != null)
            {
                var (floor, reason) = ForTest();
                why = reason;
                return floor;
            }
            why = NoRoom;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s) return null;
            var w = s.World;
            if (w.Battle || !SceneHold.FieldRoom(w.Level)) return null;
            why = Loading;
            if (w.MapChange || w.MapLoading) return null;
            why = Reading;
            Source.Game = game;
            return Shared.At(w.Level, w.Map, s.Update, Time.realtimeSinceStartupAsDouble, Source);
        }

        private sealed class GameSource : ISource
        {
            public FfxGame Game = null!;

            public Task<WalkMeshFloor?> Read(string level, int map)
            {
                // the map view may have parsed this room already: then only the sampler is left to make
                var known = MapView.Instance is { RoomReady: true, RoomData: { Walk: { } walk } data } view
                    && view.Level == level && data.Map == map ? walk : null;
                return Read(Game, level, map, known);
            }

            private static Task<WalkMeshFloor?> Read(FfxGame game, string level, int map, WalkMesh? known) => FrameWorkers.Run(() =>
            {
                var mesh = known ?? MapData.Parse(game.ClassicMapGameData(level), map)?.Walk;
                return mesh != null ? new WalkMeshFloor(mesh) : null;
            });

            public bool Kinds(uint[] into) => Game.ReadWalkKindMap(into);
        }
    }
}
