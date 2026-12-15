// FFXU (lane B412, capture-float): mod API version 32 — ffxu.float_word(battler, text, spec), a tracked Cinzel word
// that plays over a battler and floats away (the bundled capture-helper says CAPTURED with it).
using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        public const int MaxHudWords = 16, MaxHudWordsPerMod = 6;
        /// <summary>Longest text a float word may have (letters, digits, spaces and ASCII punctuation).</summary>
        public const int FloatWordTextMaxLength = 16;
        /// <summary>The default float word colour: teal, the capture badge's colour for a fiend already captured.</summary>
        public const uint DefaultWordRgb = 0x84C8BA;

        private static readonly string[] WordStyleNames = { "ring", "net", "plain" };
        private static readonly string[] WordAnchorNames = { "center", "head" };

        private readonly List<ModHudWordTrigger> _hudWords = new List<ModHudWordTrigger>(MaxHudWords);
        private long _hudWordSeq;

        /// <summary>Lane B412 (API 32): float words queued by mods and not yet taken by the HUD view (empty while none play).</summary>
        public IReadOnlyList<ModHudWordTrigger> HudWords => _hudWords;

        /// <summary>The HUD view took every word queued up to <paramref name="upToSeq"/>.</summary>
        internal void ClearConsumedWords(long upToSeq)
        {
            for (int i = _hudWords.Count - 1; i >= 0; i--)
                if (_hudWords[i].Seq <= upToSeq) _hudWords.RemoveAt(i);
        }

        private void Api32(Mod m, Table ffxu)
        {
            ffxu.Set("float_word", DynValue.NewCallback((c, a) => FloatWordCall(m, a), "float_word"));
        }

        private DynValue FloatWordCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "float_word");
            if (a.Count < 2) throw new ScriptRuntimeException("ffxu.float_word: expected (battler, text, spec)");
            int battler = ParseBadgeBattler(a[0], "ffxu.float_word");
            var tv = a[1];
            if (tv.Type != DataType.String)
                throw new ScriptRuntimeException($"ffxu.float_word: text must be a string of 1 to {FloatWordTextMaxLength} characters");
            var w = new ModHudWordTrigger
            {
                ModId = m.Id, Battler = battler, Text = FloatWordText(tv.String, "ffxu.float_word"),
                Style = ModHudWordStyle.Ring, Anchor = ModHudWordAnchor.Center, Rgb = DefaultWordRgb,
                Size = 30f, Spacing = 0.18f, Duration = 0.9f, Rise = 44f, Scale = 1f, Glow = 1f, Seq = ++_hudWordSeq,
            };
            if (a.Count > 2 && !a[2].IsNil())
            {
                var sv = a[2];
                if (sv.Type != DataType.Table) throw new ScriptRuntimeException("ffxu.float_word: spec must be a table");
                var spec = sv.Table;
                var where = new Where("ffxu.float_word");
                w.Style = (ModHudWordStyle)Choice(spec, "style", WordStyleNames, 0, where);
                w.Anchor = (ModHudWordAnchor)Choice(spec, "anchor", WordAnchorNames, 0, where);
                w.Rgb = ParseWordColor(spec.Get("color"), DefaultWordRgb, "color", "ffxu.float_word");
                w.Size = (float)WordNumber(spec, "size", w.Size, 12, 64, "ffxu.float_word");
                w.Spacing = (float)WordNumber(spec, "spacing", w.Spacing, -0.1, 1.0, "ffxu.float_word");
                w.Duration = (float)WordNumber(spec, "duration", w.Duration, 0.2, 6.0, "ffxu.float_word");
                w.Rise = (float)WordNumber(spec, "rise", w.Rise, -100, 200, "ffxu.float_word");
                w.X = (float)WordNumber(spec, "x", 0, -2000, 2000, "ffxu.float_word");
                w.Y = (float)WordNumber(spec, "y", 0, -2000, 2000, "ffxu.float_word");
                w.Scale = (float)WordNumber(spec, "scale", 1, 0.5, 2.0, "ffxu.float_word");
                w.Glow = (float)WordNumber(spec, "glow", 1, 0, 2.0, "ffxu.float_word");
            }

            // A new word for the same battler replaces the mod's queued one for it; a mod keeps at most
            // MaxHudWordsPerMod words waiting (its oldest goes first).
            int firstMod = -1, modWords = 0;
            for (int i = 0; i < _hudWords.Count; i++)
            {
                if (_hudWords[i].ModId != m.Id) continue;
                if (_hudWords[i].Battler == battler) { _hudWords.RemoveAt(i); i--; continue; }
                if (firstMod < 0) firstMod = i;
                modWords++;
            }
            if (modWords >= MaxHudWordsPerMod) _hudWords.RemoveAt(firstMod);
            if (_hudWords.Count >= MaxHudWords) return DynValue.False;
            _hudWords.Add(w);
            return DynValue.True;
        }

        /// <summary>A float word's text: trimmed, upper case and printable ASCII, 1 to <see cref="FloatWordTextMaxLength"/> characters.</summary>
        internal static string FloatWordText(string raw, string fn)
        {
            string s = (raw ?? "").Trim();
            if (s.Length == 0 || s.Length > FloatWordTextMaxLength)
                throw new ScriptRuntimeException($"{fn}: text must be 1 to {FloatWordTextMaxLength} characters");
            foreach (char c in s)
                if (c < 0x20 || c > 0x7E)
                    throw new ScriptRuntimeException($"{fn}: text must be ASCII letters, digits, spaces or punctuation");
            return s.ToUpperInvariant();
        }

        private static double WordNumber(Table t, string key, double fallback, double lo, double hi, string fn)
        {
            var v = t.Get(key);
            if (v.IsNil()) return fallback;
            if (v.CastToNumber() is not double d || double.IsNaN(d) || double.IsInfinity(d))
                throw new ScriptRuntimeException($"ffxu.float_word: '{key}' must be a number");
            return Clamp(d, lo, hi);
        }

        /// <summary>A float word's colour: a name of <see cref="ParseWordColor"/>, <c>#rrggbb</c>, or an <c>0xRRGGBB</c> number.</summary>
        private static uint ParseWordColor(DynValue v, uint fallback, string field, string fn)
        {
            if (v.IsNil()) return fallback;
            if (v.Type == DataType.Number)
            {
                if (double.IsNaN(v.Number) || double.IsInfinity(v.Number) || v.Number < 0 || v.Number > 0xFFFFFF)
                    throw new ScriptRuntimeException($"{fn}: '{field}' number must be in 0..0xFFFFFF");
                return (uint)v.Number & 0xFFFFFFu;
            }
            if (v.Type != DataType.String)
                throw new ScriptRuntimeException($"{fn}: '{field}' must be a color string or 0xRRGGBB number");
            string s = v.String.Trim();
            if (s.Length == 0) throw new ScriptRuntimeException($"{fn}: '{field}' cannot be empty");
            switch (s.ToLowerInvariant())
            {
                case "gold": return 0xF3C787;
                case "teal": return 0x84C8BA;
                case "cyan": return 0x7EF7D6;
                case "crimson": case "red": return 0xFF7A88;
                case "doom": case "purple": return 0xFF7A9C;
                case "amber": case "orange": return 0xFFB86C;
                case "green": return 0x8CE69B;
                case "muted": return 0xA3ADAE;
                case "text": case "white": return 0xF4F5F9;
            }
            if (ModColors.TryParse(s, out uint rgba)) return rgba >> 8;
            throw new ScriptRuntimeException($"{fn}: unknown {field} '{s}'");
        }
    }
}
