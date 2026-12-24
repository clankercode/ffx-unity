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
    /// is refused whole, since half a code pastes as a wrong one; and nothing the player could not see (control characters,
    /// marks that turn text round). Lines and tabs stay. There is no way to read it.
    /// </summary>
    public sealed class ModClipboardGate
    {
        /// <summary>The most text of one copy, in UTF-8 bytes.</summary>
        public const int MaxBytes = 4096;

        private readonly ModPlayerHandler _player;
        private readonly Action<string> _write;

        /// <param name="write">Where a copy goes; null for the machine's clipboard. Tests always give one.</param>
        public ModClipboardGate(ModPlayerHandler player, Action<string> write = null)
        {
            _player = player ?? throw new ArgumentNullException(nameof(player));
            _write = write ?? WriteSystem;
        }

        private static void WriteSystem(string text) => GUIUtility.systemCopyBuffer = text;

        /// <summary><c>ffxu.clipboard.set(text)</c>: true, or nil and why.</summary>
        public DynValue Call(string modId, CallbackArguments a)
        {
            var text = a[0];
            string refused = Set(modId, text.Type == DataType.Number ? text.ToPrintString() : a.AsType(0, "set", DataType.String).String);
            return refused == null ? DynValue.True : DynValue.NewTuple(DynValue.Nil, DynValue.NewString(refused));
        }

        /// <summary>Copies <paramref name="text"/>. Null when it did, else why not (then the clipboard is as it was).</summary>
        public string Set(string modId, string text)
        {
            if (!_player.Inside(modId)) return "only after the player's own press: in a click, a change, a key or a menu row";
            if (string.IsNullOrEmpty(text)) return "there is no text to copy";
            if (text.Length > MaxBytes || Encoding.UTF8.GetByteCount(text) > MaxBytes) return "the text is over 4 KiB";
            string plain = ModPlainText.Lines(text, MaxBytes, tabs: true);
            if (plain.Length == 0) return "there is no text to copy";
            try { _write(plain); }
            catch (Exception e) { return "the clipboard did not take it: " + e.Message; }
            return null;
        }
    }
}
