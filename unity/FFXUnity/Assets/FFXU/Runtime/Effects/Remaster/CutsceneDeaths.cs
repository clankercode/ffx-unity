// FFXU (lane B447 seymour-pyreflies): the cutscene deaths that release Remastered pyreflies, one table row each.
using System;
using FFXU.Api;
using UnityEngine;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// Lane B447: deaths the game plays in a cutscene, not in a battle, send no effect event (no FxEvent, so
    /// B109/B428's battle deaths never see them). The game ends such a body by lowering its actor alpha
    /// (<c>Actor.Alpha</c>, from 1 to 0 over the scene). Each row names a room and a model; when the game starts
    /// that fade outside a battle, the Remastered look releases <see cref="Row.Bursts"/> PyreSmoke bursts of
    /// <see cref="Row.Flies"/> lights each from the body's own surface (<see cref="PyreSmoke.TriggerFromRig"/>),
    /// <see cref="Row.Spacing"/> seconds apart, so the lights leave the body as it fades. Classic draws nothing here:
    /// the watcher only runs while the pyreflies replacement is on (<see cref="RemasterRuntime"/>).
    /// To add a death (Seymour's earlier ends, Yunalesca), add a row: the room code (<c>/map/mtgz/mtgz02/</c> is
    /// <c>mtgz02</c>) and the model (the snapshot's <c>Actor.Model</c>).
    /// </summary>
    public static class CutsceneDeaths
    {
        public readonly struct Row
        {
            public readonly string Map, Model;
            public readonly int Bursts, Flies;
            public readonly float Spacing;
            public Row(string map, string model, int bursts, int flies, float spacing)
            { Map = map; Model = model; Bursts = bursts; Flies = flies; Spacing = spacing; }
        }

        /// <summary>
        /// The table. Seymour Flux on Mt. Gagazet (owner report 2026-12-16_0640_mtgz02, "a whole bunch"): three bursts a
        /// third of a second apart. Lane B581: a row's <see cref="Row.Flies"/> 0 counts each burst's lights from the body's
        /// own size (<see cref="PyreSmoke.CountForRadius"/>, as a battle death's), held to the row's share of the shared
        /// budget (<see cref="FliesPerBurst"/>), so a big body's end releases 100-200 lights in all.
        /// </summary>
        public static readonly Row[] Rows =
        {
            new Row("mtgz02", "m142", 3, 0, 0.35f),
        };

        /// <summary>
        /// Lane B581: the most lights one burst of <paramref name="r"/> releases: its own count, or (0) the body's, never
        /// more than its share of <see cref="PyreSmoke.MaxBurstFlies"/> so the row's bursts all show at once.
        /// </summary>
        public static int FliesPerBurst(in Row r) => Math.Max(PyreSmoke.Flies, PyreSmoke.MaxBurstFlies / Math.Max(1, r.Bursts));

        /// <summary>The row for this room and model, or -1.</summary>
        public static int Find(string? map, string? model)
        {
            if (string.IsNullOrEmpty(map) || string.IsNullOrEmpty(model)) return -1;
            for (int i = 0; i < Rows.Length; i++)
                if (string.Equals(Rows[i].Map, map, StringComparison.Ordinal) && string.Equals(Rows[i].Model, model, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        /// <summary>How far the alpha must fall in one update to count as the game's fade, not noise.</summary>
        public const float FadeStep = 0.01f;

        /// <summary>
        /// Whether the game starts its fade of a body this update: its alpha fell from <paramref name="previous"/> to
        /// <paramref name="now"/> by more than <see cref="FadeStep"/>, outside a battle, while the game draws it.
        /// </summary>
        public static bool FadeStarts(float previous, float now, bool battle, bool drawn) =>
            !battle && drawn && previous - now > FadeStep;

        /// <summary>How many of a row's bursts are due <paramref name="secondsSinceStart"/> after its fade began.</summary>
        public static int BurstsDue(in Row r, float secondsSinceStart)
        {
            if (float.IsNaN(secondsSinceStart) || secondsSinceStart < 0f) return 0;
            if (r.Spacing <= 0f || float.IsInfinity(secondsSinceStart)) return r.Bursts;
            float steps = secondsSinceStart / r.Spacing;
            if (steps >= r.Bursts) return r.Bursts;
            return Math.Min(r.Bursts, 1 + (int)steps);
        }

        /// <summary>
        /// Follows the table's bodies in the room shown and plays their bursts. One body at a time is enough: each row
        /// is one boss's end. Allocates nothing per frame.
        /// </summary>
        internal sealed class Watcher
        {
            private string? _level, _map;
            private bool _mapHasRow;
            private int _row = -1, _slot = -1, _fired;
            private float _alpha = -1f, _since;
            private bool _fading, _done, _forget;
            private uint _seed = 1u, _update;

            /// <summary>The bursts played since the start (for the checks and the log).</summary>
            public int Played { get; private set; }

            /// <summary>Forgets the body followed (another room, or the replacement switched off).</summary>
            public void Kill() { _fading = _done = false; _fired = 0; _alpha = -1f; _slot = -1; _row = -1; }

            public void Tick(Snapshot s, float dt, Camera? camera, PyreSmoke? smoke)
            {
                if (!string.Equals(_level, s.World.Level, StringComparison.Ordinal))
                {
                    _level = s.World.Level;
                    _map = FFXU.Runtime.Looks.Fire.FieldPyreflyArt.MapCodeOf(_level);
                    _mapHasRow = false;
                    if (_map != null) for (int i = 0; i < Rows.Length && !_mapHasRow; i++) _mapHasRow = Rows[i].Map == _map;
                    Kill();
                }
                // Review (B447): a save of the same room loaded sends the updates back; the level does not change,
                // so the fade under way (and the body followed) belong to the game before the load.
                if (s.Update < _update) Kill();
                _update = s.Update;
                if (!_mapHasRow || smoke == null) return;
                if (!_fading) Follow(s);
                if (!_fading || _row < 0) return;
                if (_forget) { smoke.ForgetHeldBody(); _forget = false; }
                var row = Rows[_row];
                if (_fired > 0 && dt > 0f) _since += dt;
                int due = BurstsDue(in row, _since);
                while (_fired < due)
                {
                    int points = camera != null ? smoke.TriggerFromRig((ushort)_slot, camera, _seed + (uint)_fired * 7919u, row.Flies, holdBody: true, most: FliesPerBurst(in row)) : 0;
                    _fired++; Played++;
                    Debug.Log($"ffxu cutscene death: burst {_fired}/{row.Bursts} of {smoke.LastFlyCount} lights from {points} body points (body {smoke.LastBodyRadius:F1})");
                }
                // review (B447): the last burst lets the kept body go
                if (_fired >= row.Bursts) { _fading = false; _done = true; smoke.ForgetHeldBody(); }
            }

            /// <summary>Finds the row's body in the room and notices the update the game starts its fade.</summary>
            private void Follow(Snapshot s)
            {
                var actors = s.Actors;
                for (int i = 0; i < actors.Count; i++)
                {
                    var a = actors[i];
                    if (_slot >= 0) { if (a.Slot != _slot) continue; }
                    else
                    {
                        int r = Find(_map, a.Model);
                        if (r < 0) continue;
                        _slot = a.Slot; _row = r;
                    }
                    // Review (B447): only an alpha the game draws counts. A body hidden at full alpha and then shown at
                    // a low one fades in; comparing against the hidden alpha read that as a fade out.
                    bool drawn = a.Drawn && a.Hidden == 0;
                    if (!drawn) { _alpha = -1f; return; }
                    // a body shown whole again (a load into the room, the scene played again) may end again
                    if (_done && a.Alpha >= 1f - FadeStep) _done = false;
                    if (!_done && _alpha >= 0f && FadeStarts(_alpha, a.Alpha, s.World.Battle, drawn))
                    {
                        _fading = true; _since = 0f; _fired = 0; _seed = (uint)a.Slot * 2654435761u + s.Update; _forget = true;
                        Debug.Log($"ffxu cutscene death: {_map} {a.Model} slot {a.Slot} fades ({_alpha:F2} -> {a.Alpha:F2}) at update {s.Update}");
                    }
                    _alpha = a.Alpha;
                    return;
                }
                // the body left the room's actors: follow the next one that comes
                _slot = -1; _row = -1; _alpha = -1f;
            }
        }
    }
}
