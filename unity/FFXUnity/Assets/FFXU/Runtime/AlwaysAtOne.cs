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

        private const string Waterfall = "the owner, 2026-12-05: \"waterfall flashing from animation at 1.5x, 2x game speed (also 4x to lesser extent). valefor fight with garuda\"";

        /// <summary>The list. Lane B43 measured what flickers in the Besaid temple and what the Besaid falls are made of
        /// (docs/lanes/briefs/B43-always-1x.md).</summary>
        internal static readonly Entry[] Entries =
        {
            // Besaid temple, the Monks' Chamber (room 146, bsyt03): the five lamps' and candles' flames and glows
            new Entry(Kind.Effect, "bsyt03-fp0", Flicker),
            new Entry(Kind.Effect, "bsyt03-fp1", Flicker),
            new Entry(Kind.Effect, "bsyt03-fp2", Flicker),
            new Entry(Kind.Effect, "bsyt03-fp3", Flicker),
            new Entry(Kind.Effect, "bsyt03-fp4", Flicker),
            // the Besaid falls in battle (bsil05_a, Valefor against Garuda): the battle map's falling-water strips and spray
            new Entry(Kind.Effect, "bsil05_a-fp0", Waterfall),
            new Entry(Kind.Effect, "bsil05_a-fp1", Waterfall),
            new Entry(Kind.Effect, "bsil05_a-fp2", Waterfall),
            new Entry(Kind.Effect, "bsil05_a-fp3", Waterfall),
            new Entry(Kind.Effect, "bsil05_a-fp4", Waterfall),
            new Entry(Kind.Effect, "bsil05_a-fp5", Waterfall),
            new Entry(Kind.Effect, "bsil05_a-fp6", Waterfall),
            new Entry(Kind.Effect, "bsil05_a-fp8", Waterfall),
            // the same falls from the field (bsil05): the main falls' sheets (fp4, fp16), their strips (13888) and splashes
            // (14464, 14528); not fp17 (the frame buffer's ripple), fp46 or fp48
            new Entry(Kind.Effect, "bsil05-fp3", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp4", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp6", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp8", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp9", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp10", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp11", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp14", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp15", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp16", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp18", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp19", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp20", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp21", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp22", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp23", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp24", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp25", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp26", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp27", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp28", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp30", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp31", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp32", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp33", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp34", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp37", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp38", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp39", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp40", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp41", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp42", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp43", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp44", Waterfall),
            new Entry(Kind.Effect, "bsil05-fp45", Waterfall),
        };

        private static HashSet<string>? _effects;

        /// <summary>For the checks and the tests: forces the switch (null: the setting, or <c>--always-1x=on|off</c>).</summary>
        internal static bool? Forced;
        private static readonly string? Argument = GameSettings.Arg("always-1x");

        /// <summary>Whether the list plays at 1× (Settings › Game, "Flickering lights at normal speed"; read every frame).</summary>
        internal static bool On => Forced ?? (Argument != null ? UserSettings.Switch(Argument, true) : UserSettings.Current.AlwaysAtOne);

        /// <summary>Whether the classic effect <paramref name="id"/> is on the hand list (null: no id).</summary>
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

        /// <summary>
        /// Lane B331: whether <paramref name="id"/> is a map's field-program effect (<c>&lt;level&gt;-fp&lt;n&gt;</c>),
        /// never a battle spell (<c>magic-*</c>) or unowned draw. Zero allocations.
        /// </summary>
        internal static bool IsFieldProgram(string? id)
        {
            if (id == null || id.Length < 5 || id.StartsWith("magic-", StringComparison.Ordinal)) return false;
            int at = id.LastIndexOf("-fp", StringComparison.Ordinal);
            if (at <= 0 || at + 3 >= id.Length) return false;
            for (int i = at + 3; i < id.Length; i++)
            {
                char ch = id[i];
                if (ch < '0' || ch > '9') return false;
            }
            return true;
        }
    }
}
