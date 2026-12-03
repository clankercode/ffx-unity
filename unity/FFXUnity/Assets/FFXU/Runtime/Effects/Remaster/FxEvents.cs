// FFXU (lane R1, fx-remaster): the game's events that recreated effects follow.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>One game event (native/include/ffx_unity_fx.h): a footstep or a battle death.</summary>
    public readonly struct FxEvent
    {
        public const int Size = 48, Footstep = 1, Death = 2;
        /// <summary><see cref="Footstep"/> or <see cref="Death"/>.</summary>
        public readonly int Kind;
        /// <summary>The game update it happened in; the snapshot showing its result has Update + 1.</summary>
        public readonly uint Update;
        /// <summary>The character's slot and id, as a snapshot's Actor (slot -1: none).</summary>
        public readonly int Slot;
        public readonly uint Id;
        /// <summary>Footstep: the step sound's kind (0 run, 1 walk, ...; 0xff none), its sound id, the ground word, the ground's effect table entry, the foot. Death: the battle actor, the death kind, the effect id, its part.</summary>
        public readonly uint A, B, C, D;
        /// <summary>Footstep: the lower foot. Death: the character. Unity space.</summary>
        public readonly Vector3 Position;
        /// <summary>The event's number since the game started (from 1).</summary>
        public readonly uint Serial;

        public FxEvent(int kind, uint update, int slot, uint id, uint a, uint b, uint c, uint d, Vector3 position, uint serial)
        { Kind = kind; Update = update; Slot = slot; Id = id; A = a; B = b; C = c; D = d; Position = position; Serial = serial; }

        /// <summary>A footstep's step sound kind; 0xff when the step has no step sound (a battle's).</summary>
        public int SoundKind => (int)A;
        public uint SoundId => B;
        /// <summary>The character's map id word: what the ground under it says.</summary>
        public uint Ground => C;
        /// <summary>The ground's entry in the game's effect table (<c>Ch_IdGetEffectTable</c>): 8 or 9 in a battle.</summary>
        public int GroundEffect => (int)(D & 0xff);
        /// <summary>A death's battle actor (0x14..0x1b the monsters) and kind (2-5 the four fades, 7 shattering).</summary>
        public int BattleActor => (int)A;
        public int DeathKind => (int)B;

        /// <summary>The owner word's key of the draws this event's classic effect makes (kind and the serial's low 16 bits).</summary>
        public uint OwnerKey => OwnerKeyOf(Kind == Footstep ? 3u : 4u, Serial);
        public static uint OwnerKeyOf(uint ownerKind, uint serial) => (ownerKind << 16) | (serial & 0xffff);
        /// <summary>The same key from a draw's owner word (<c>kind &lt;&lt; 24 | serial &lt;&lt; 8 | n</c>); 0 for none.</summary>
        public static uint OwnerKeyOfWord(uint word) => word == 0 ? 0 : ((word >> 24) << 16) | ((word >> 8) & 0xffff);

        /// <summary>Decodes the events of a native buffer into <paramref name="into"/> (appended); false when it is not whole events.</summary>
        public static bool Decode(ReadOnlySpan<byte> bytes, List<FxEvent> into)
        {
            if (bytes.Length % Size != 0) return false;
            for (int at = 0; at < bytes.Length; at += Size)
            {
                var e = bytes.Slice(at, Size);
                int kind = (int)W(e, 0);
                if (kind != Footstep && kind != Death) continue;
                var field = new Vector3(F(e, 8), F(e, 9), F(e, 10));
                if (float.IsNaN(field.x + field.y + field.z) || float.IsInfinity(field.x + field.y + field.z)) continue;
                into.Add(new FxEvent(kind, W(e, 1), (int)W(e, 2), W(e, 3), W(e, 4), W(e, 5), W(e, 6), W(e, 7), GameStateView.FieldPoint(field), W(e, 11)));
            }
            return true;
        }
        private static uint W(ReadOnlySpan<byte> e, int i) => BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(4 * i));
        private static float F(ReadOnlySpan<byte> e, int i) => BitConverter.Int32BitsToSingle((int)W(e, i));
    }

    /// <summary>
    /// What a footstep lands on, by name ("sand"; others slot in). The game says it with the ground's entry in its
    /// effect table (<see cref="FxEvent.GroundEffect"/>); a level can override an entry. Entry 2 is sand: seen on
    /// Besaid's beach (bsil00), not checked elsewhere.
    /// </summary>
    public static class FootSurfaces
    {
        public const string Sand = "sand";
        private static readonly string[] Default = new string[16];
        private static readonly Dictionary<(string Level, int Entry), string> ByLevel = new();
        static FootSurfaces() => Reset();

        public static void Reset()
        {
            Array.Clear(Default, 0, Default.Length);
            ByLevel.Clear();
            Default[2] = Sand;
        }
        /// <summary>Names effect table entry <paramref name="entry"/> everywhere (null: no surface).</summary>
        public static void Map(int entry, string surface) { if (entry >= 0 && entry < Default.Length) Default[entry] = surface; }
        /// <summary>Names it on one level (the level's short name, e.g. "bsil00"); "" there means no surface.</summary>
        public static void MapLevel(string level, int entry, string surface) => ByLevel[(level, entry)] = surface;

        /// <summary>The surface of a footstep on <paramref name="level"/> (a snapshot's World.Level or its short name), or null.</summary>
        public static string Of(in FxEvent e, string level)
        {
            int entry = e.GroundEffect;
            if (ByLevel.Count != 0 && ByLevel.TryGetValue((ShortLevel(level), entry), out var named)) return named.Length == 0 ? null : named;
            return entry < Default.Length ? Default[entry] : null;
        }

        private static string _lastLevel, _lastShort = "";
        /// <summary>"/map/bsil/bsil00/" as "bsil00" (cached: no allocation per event).</summary>
        public static string ShortLevel(string level)
        {
            if (string.IsNullOrEmpty(level)) return "";
            if (ReferenceEquals(level, _lastLevel) || level == _lastLevel) return _lastShort;
            int end = level.Length;
            while (end > 0 && level[end - 1] == '/') end--;
            int start = end;
            while (start > 0 && level[start - 1] != '/') start--;
            _lastLevel = level;
            return _lastShort = level.Substring(start, end - start);
        }
    }

    /// <summary>
    /// The game's clock as the frames show it: seconds of game updates (30 a second), advanced by the update the
    /// views interpolate to. No new update means no time: a paused or held game freezes the effects, and a faster or
    /// slower game (the speed setting) carries them with it.
    /// </summary>
    public struct EffectClock
    {
        public const double UpdatesPerSecond = 30;
        private double _last;
        private bool _started;
        /// <summary>Effect seconds so far.</summary>
        public double Now { get; private set; }
        /// <summary>Where the frame is, in updates: the one being shown plus the way to the next.</summary>
        public double Shown { get; private set; }

        /// <summary>
        /// Advances to the frame at <paramref name="alpha"/> between updates current - 1 and current; the seconds
        /// passed. <paramref name="frozen"/> (the game's own pause, a menu over it) passes none.
        /// </summary>
        public float Advance(long current, float alpha, bool frozen = false)
        {
            double at = current - 1 + Mathf.Clamp01(alpha);
            double dt = _started && !frozen ? (at - _last) / UpdatesPerSecond : 0;
            _started = true; _last = at; Shown = at;
            // a new game or a loaded save restarts the update count; a long stall is one step, not a jump
            if (dt < 0) dt = 0;
            else if (dt > 0.25) dt = 1 / UpdatesPerSecond;
            Now += dt;
            return (float)dt;
        }
    }
}
