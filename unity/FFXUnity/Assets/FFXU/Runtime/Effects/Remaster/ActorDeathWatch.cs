// FFXU: a boss can leave the battle without the game calling its death effect (Geneaux: the battler is gone, the
// actor stays at alpha 1, then the battle hides it). The native op_et_eff hook is authoritative for the deaths it
// sees; this watches the battle's battler/actor lists for a monster that disappeared without one. It fires at most
// once per battler and leaves ordinary deaths alone.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.Effects.Remaster
{
    internal sealed class ActorDeathWatch
    {
        /// <summary>A monster's death the game did not announce through its death-effect call.</summary>
        internal readonly struct Death
        {
            internal readonly int Slot, Battler, ActorId;
            internal readonly Vector3 Position;
            internal readonly uint Update;
            internal Death(int slot, int battler, int actorId, Vector3 position, uint update)
            { Slot = slot; Battler = battler; ActorId = actorId; Position = position; Update = update; }
        }

        private sealed class Track
        {
            internal int Slot = -1, ActorId;
            internal Vector3 Position;
            internal bool Alive, Fired;
            internal uint GoneAt;
        }

        private static readonly Comparison<Actor> BySlot = (a, b) => a.Slot.CompareTo(b.Slot);
        private static readonly Comparison<Battler> ByIndex = (a, b) => a.Index.CompareTo(b.Index);
        private readonly Dictionary<int, Track> _tracks = new();
        private readonly Dictionary<int, uint> _native = new();
        private readonly List<Actor> _actors = new();
        private readonly List<Battler> _battlers = new();
        private readonly HashSet<int> _present = new();
        private string _level = "";

        /// <summary>The native hook saw this actor's death effect in this update: the fallback must not duplicate it.</summary>
        internal void NoteNative(in FxEvent e)
        {
            if (e.Kind != FxEvent.Death || e.Slot < 0) return;
            _native[e.Slot] = e.Update;
        }

        /// <summary>Forget a battle or room's state (the tests and map changes).</summary>
        internal void Reset()
        {
            _tracks.Clear();
            _native.Clear();
            _actors.Clear();
            _battlers.Clear();
            _present.Clear();
            _level = "";
        }

        /// <summary>
        /// One frame of a battle. Calls <paramref name="died"/> for each monster that was alive and is gone (or HP 0)
        /// without a native death event in the last few updates. The callback runs after a two-update grace period,
        /// so an event that arrives with the next snapshot wins.
        /// </summary>
        internal void Tick(Snapshot s, Action<Death> died)
        {
            if (s.World.Level != _level)
            {
                Reset();
                _level = s.World.Level;
            }
            if (!s.World.Battle)
            {
                _tracks.Clear();
                _native.Clear();
                return;
            }

            _actors.Clear();
            _battlers.Clear();
            _present.Clear();
            for (int i = 0; i < s.Actors.Count; i++) if (s.Actors[i].Kind == 1) _actors.Add(s.Actors[i]);
            for (int i = 0; i < s.Battlers.Count; i++) if (s.Battlers[i].Index >= 0x14) _battlers.Add(s.Battlers[i]);
            _actors.Sort(BySlot);
            _battlers.Sort(ByIndex);

            // The battle's actor indices and the character slots are different numbers. Their order agrees: the
            // first monster battler is the first monster actor. Keep the mapping once made, so a battler that
            // leaves the list still names its actor.
            for (int i = 0; i < _battlers.Count; i++)
            {
                var b = _battlers[i];
                _present.Add(b.Index);
                if (!_tracks.TryGetValue(b.Index, out var track)) _tracks[b.Index] = track = new Track();
                if (i < _actors.Count)
                {
                    var a = _actors[i];
                    track.Slot = a.Slot;
                    track.ActorId = a.Id;
                    track.Position = a.Position;
                }
                if (b.MaxHp <= 0)
                {
                    if (track.Alive && track.GoneAt == 0) track.GoneAt = s.Update;
                    continue;
                }
                if (b.Exists && !b.Dead && b.Hp > 0) { track.Alive = true; track.GoneAt = 0; continue; }
                // HP 0, the game's Dead bit, or a battler on its way out: gone, though still listed this frame.
                if (track.Alive && track.GoneAt == 0) track.GoneAt = s.Update;
            }

            foreach (var pair in _tracks)
            {
                var track = pair.Value;
                if (!track.Alive || track.Fired) continue;
                if (_present.Contains(pair.Key) && track.GoneAt == 0) continue;
                if (track.GoneAt == 0) track.GoneAt = s.Update;
                if (s.Update - track.GoneAt < 2) continue;
                track.Fired = true;
                if (track.Slot < 0 || _native.TryGetValue(track.Slot, out uint at) && s.Update - at <= 8) continue;
                died(new Death(track.Slot, pair.Key, track.ActorId, track.Position, s.Update));
            }
        }
    }
}