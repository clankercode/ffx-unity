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

        /// <summary>Lane B478: how long after battle_end a float word is still taken (a mod words the battle's last capture then).</summary>
        internal const double BattleTailSeconds = 2.5;
        private double _battleTailUntil = double.NegativeInfinity;

        /// <summary>
        /// Lane B478: true from battle_end until <see cref="BattleTailSeconds"/> have passed, a battle began, the room
        /// changed or every mod was unloaded (<see cref="UnloadAll"/>). A capture and the end of its battle can reach a mod in one read, and the word comes with
        /// battle_end, the battle's flag already down.
        /// </summary>
        internal bool BattleTail => _clock() < _battleTailUntil;
        private void BeginBattleTail() => _battleTailUntil = _clock() + BattleTailSeconds;
        private void EndBattleTail() => _battleTailUntil = double.NegativeInfinity;

        /// <summary>
        /// Lane B478: told every event the host fires (the runtime's <c>--float-word-trace</c> lists them beside the
        /// words); null unless that trace is on, so nothing is called.
        /// </summary>
        internal Action<ModEvent> EventFired;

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
            const string fn = "ffxu.float_word";
            UiCall(m, "float_word");
            if (a.Count < 2) throw new ScriptRuntimeException($"{fn}: expected (battler, text, spec)");
            int battler = ParseBadgeBattler(a[0], fn);
            var tv = a[1];
            if (tv.Type != DataType.String)
                throw new ScriptRuntimeException($"{fn}: text must be a string of 1 to {FloatWordTextMaxLength} characters");
            string text = FloatWordText(tv.String, fn);
            int style = 0, anchor = 0;
            uint rgb = DefaultWordRgb;
            double size = 30, spacing = 0.18, duration = 0.9, rise = 44, x = 0, y = 0, scale = 1, glow = 1;
            if (a.Count > 2 && !a[2].IsNil())
            {
                var sv = a[2];
                if (sv.Type != DataType.Table) throw new ScriptRuntimeException($"{fn}: spec must be a table");
                var spec = sv.Table;
                var where = new Where(fn);
                style = Choice(spec, "style", WordStyleNames, 0, where);
                anchor = Choice(spec, "anchor", WordAnchorNames, 0, where);
                rgb = ParseWordColor(spec.Get("color"), DefaultWordRgb, "color", fn);
                size = WordNumber(spec, "size", size, 12, 64, fn);
                spacing = WordNumber(spec, "spacing", spacing, -0.1, 1.0, fn);
                duration = WordNumber(spec, "duration", duration, 0.2, 6.0, fn);
                rise = WordNumber(spec, "rise", rise, -100, 200, fn);
                x = WordNumber(spec, "x", x, -2000, 2000, fn);
                y = WordNumber(spec, "y", y, -2000, 2000, fn);
                scale = WordNumber(spec, "scale", scale, 0.5, 2.0, fn);
                glow = WordNumber(spec, "glow", glow, 0, 2.0, fn);
            }

            // A word plays over a battler in a battle, and after the battle it plays on to the end of its time (lane
            // B478). It is taken in a battle and for BattleTailSeconds after battle_end (a mod words the battle's last
            // capture as the battle ends). Later, outside a battle, there is nothing to float over, so nothing is
            // queued and no HUD view is made only to drop it. The arguments are checked first, as always: a bad one
            // stops the mod wherever it floats.
            if (!_state.Battle && !BattleTail) return DynValue.False;

            var w = new ModHudWordTrigger
            {
                ModId = m.Id, Battler = battler, Text = text, Style = (ModHudWordStyle)style, Anchor = (ModHudWordAnchor)anchor,
                Rgb = rgb, Size = (float)size, Spacing = (float)spacing, Duration = (float)duration, Rise = (float)rise,
                X = (float)x, Y = (float)y, Scale = (float)scale, Glow = (float)glow, Seq = ++_hudWordSeq,
            };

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
                throw new ScriptRuntimeException($"{fn}: '{key}' must be a number");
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
