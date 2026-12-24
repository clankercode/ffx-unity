// FFXU (lane ui-api66-foundations): mod API 66: ffxu.clipboard.set(text), the only way a mod's words reach the clipboard.
using System;
using System.Text;
using MoonSharp.Interpreter;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// Copies a mod's text for the player. The clipboard is the player's, shared with every program, so: only inside a handler
    /// the player caused (<see cref="ModPlayerHandler"/>), never from <c>update</c>; <see cref="MaxBytes"/> at most, and more
    /// is refused whole, since half a code pastes as a wrong one; one copy for each press; and nothing the player could not see
    /// (<see cref="ModPlainText"/>). Lines and tabs stay. There is no way to read it.
    /// </summary>
    public sealed class ModClipboardGate
    {
        /// <summary>The most text of one copy, in UTF-8 bytes.</summary>
        public const int MaxBytes = 4096;

        private readonly ModPlayerHandler _player;
        private readonly Action<string> _write;
        /// <summary>The press (<see cref="ModPlayerHandler.Press"/>) that has had its copy.</summary>
        private long _copiedIn;

        /// <param name="write">Where a copy goes; null for the machine's clipboard. Tests always give one.</param>
        public ModClipboardGate(ModPlayerHandler player, Action<string> write = null)
        {
            _player = player ?? throw new ArgumentNullException(nameof(player));
            _write = write ?? WriteSystem;
        }

        private static void WriteSystem(string text) => GUIUtility.systemCopyBuffer = text;

        /// <summary><c>ffxu.clipboard.set(text)</c>: true, or nil and why.</summary>
        /// <param name="budget">The mod's (<c>Mod.Budget</c>), which pays for the text; it stops the mod when it is spent.</param>
        public DynValue Call(string modId, CallbackArguments a, ModBudget budget)
        {
            var text = a[0];
            string refused = Set(modId, text.Type == DataType.Number ? text.ToPrintString() : a.AsType(0, "set", DataType.String).String, budget);
            return refused == null ? DynValue.True : DynValue.NewTuple(DynValue.Nil, DynValue.NewString(refused));
        }

        /// <summary>Copies <paramref name="text"/>. Null when it did, else why not (then the clipboard is as it was).</summary>
        public string Set(string modId, string text, ModBudget budget = null)
        {
            budget?.Charge(1 + (text?.Length ?? 0) / 8); // as a text_input's words, and for a refusal too: a loop of them must end
            if (!_player.Inside(modId)) return "only after the player's own press: in a click, a change, a key or a menu row";
            if (_copiedIn == _player.Press) return "one copy for each press, and this press has had it";
            if (string.IsNullOrEmpty(text)) return "there is no text to copy";
            if (text.Length > MaxBytes || Encoding.UTF8.GetByteCount(text) > MaxBytes) return "the text is over 4 KiB";
            string plain = ModPlainText.Lines(text, MaxBytes, tabs: true);
            if (plain.Length == 0) return "there is no text to copy";
            _copiedIn = _player.Press;
            try { _write(plain); }
            catch (Exception e) { return "the clipboard did not take it: " + e.Message; }
            return null;
        }
    }
}
