// FFXU (lane B43, always-1x): the animations that play at normal speed whatever the game speed.
#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime
{
    /// <summary>
    /// "Always 1×" (GLOSSARY.md): animations that play on the wall clock at the game's normal rate whatever the game
    /// speed (<c>[</c> and <c>]</c>), because sped up they look wrong. Music and ambience do the same in the mixer (lane
    /// B24); this is the list for what is drawn. FFXU only changes what it shows: nothing is written to the game.
    /// <para>To add one: an <see cref="Entry"/> below with its kind, its name as the game has it, and the reason (the
    /// owner's words). Only animations the game steps on its own clock belong here, never one a script or the field code
    /// sets (that wins: it is part of the story).</para>
    /// </summary>
    internal static class AlwaysAtOne
    {
        internal enum Kind
        {
            /// <summary>A classic effect by its stable id (<c>EffectOwners.IdAt</c>: <c>&lt;level&gt;-fp&lt;n&gt;</c>, a
            /// field program of the room's map; <c>magic-&lt;id&gt;</c>, a battle effect).</summary>
            Effect,
        }

        internal readonly struct Entry
        {
            public readonly Kind Kind;
            public readonly string Name;
            public readonly string Why;
            public Entry(Kind kind, string name, string why) { Kind = kind; Name = name; Why = why; }
        }

        private const string Flicker = "the owner, 2026-12-05: \"light flickering (eg in besaid temple) is distracting at higher speeds and doesn't look great, so we should just keep it at 1x\"";

        /// <summary>The list. Lane B43 measured what flickers in the Besaid temple (docs/lanes/briefs/B43-always-1x.md).</summary>
        internal static readonly Entry[] Entries =
        {
            // Besaid temple, the Monks' Chamber (room 146, bsyt03): the five lamps' and candles' flames and glows
            new Entry(Kind.Effect, "bsyt03-fp0", Flicker),
            new Entry(Kind.Effect, "bsyt03-fp1", Flicker),
            new Entry(Kind.Effect, "bsyt03-fp2", Flicker),
            new Entry(Kind.Effect, "bsyt03-fp3", Flicker),
            new Entry(Kind.Effect, "bsyt03-fp4", Flicker),
        };

        private static HashSet<string>? _effects;

        /// <summary>For the checks and the tests: forces the switch (null: the setting, or <c>--always-1x=on|off</c>).</summary>
        internal static bool? Forced;
        private static readonly string? Argument = GameSettings.Arg("always-1x");

        /// <summary>Whether the list plays at 1× (Settings › Game, "Flickering lights at normal speed"; read every frame).</summary>
        internal static bool On => Forced ?? (Argument != null ? UserSettings.Switch(Argument, true) : UserSettings.Current.AlwaysAtOne);

        /// <summary>Whether the classic effect <paramref name="id"/> is on the list (null: no id).</summary>
        internal static bool Effect(string? id)
        {
            if (id == null) return false;
            if (_effects == null)
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                foreach (var e in Entries) if (e.Kind == Kind.Effect) set.Add(e.Name);
                _effects = set;
            }
            return _effects.Contains(id);
        }
    }
}
