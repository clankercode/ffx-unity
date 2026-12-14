// FFXU (lane B29, message-text): the game's button icon codes ({BTN:c}, code 0x0b c) as game buttons.
namespace FFXU.Runtime.UI.Text
{
    /// <summary>
    /// What the argument of the text's button icon (<c>0b c</c>) stands for. The game draws <c>c</c> with
    /// <c>TOAdpButtonIconRGBA</c> (system.md): the digits '0'..'9' are the pad's buttons (shape <c>c + 0x230</c>;
    /// '1' and '2' swap with the confirm-button setting, so they are Circle and Cross), and '@'..'O' are the d-pad,
    /// one arrow per set bit of the low four (1 up, 2 right, 4 down, 8 left). Checked against the game's English
    /// text: "{0b:31}: Confirm", "{0b:32}: Back", "Move far {0b:41} / near {0b:44}", "{0b:39}: Exit" (Select).
    /// </summary>
    internal static class ButtonCodes
    {
        /// <summary>The game button for a digit code, in the order of the PS2 shapes from 0x230.</summary>
        private static readonly GameButton[] Digits =
        {
            GameButton.Triangle, GameButton.Circle, GameButton.Cross, GameButton.Square,
            GameButton.L1, GameButton.R1, GameButton.L2, GameButton.R2, GameButton.Start, GameButton.Select,
        };

        /// <summary>The d-pad bits of '@'..'O', in bit order.</summary>
        private static readonly GameButton[] Directions = { GameButton.Up, GameButton.Right, GameButton.Down, GameButton.Left };

        /// <summary>
        /// The game button a code stands for, or null. The PC help pages use 0x20..0x22 where the PS2 ones have '4',
        /// '5' and '7': the PC binding slots 38, 36 and 37 (the A, Home and End keys, platform.md), which stand in for
        /// L1, R1 and R2 there (ffx-rust <c>MESSAGE_INPUT_MAP</c>); FFXU sends the PS2 buttons, so they are those.
        /// </summary>
        internal static GameButton? Button(byte code) => code switch
        {
            >= (byte)'0' and <= (byte)'9' => Digits[code - '0'],
            0x20 => GameButton.L1,
            0x21 => GameButton.R1,
            0x22 => GameButton.R2,
            _ => null,
        };

        /// <summary>
        /// The label FFXU draws for code <paramref name="code"/> on the current device; null for a code it does not
        /// know. '@' alone (no direction) is the whole d-pad.
        /// </summary>
        internal static string Label(byte code) => Label(code, ButtonGlyphs.Current);

        internal static string Label(byte code, PromptDevice device) => Label(code, UserSettings.Current, device);

        /// <summary>The same with the bindings in <paramref name="prefs"/> (lane B361).</summary>
        internal static string Label(byte code, UserSettings prefs, PromptDevice device)
        {
            if (Button(code) is { } button) return ButtonGlyphs.Label(prefs, button, device);
            if (code < (byte)'@' || code > (byte)'O') return null;
            int bits = code & 0xf;
            if (bits == 0) return device == PromptDevice.Keyboard ? "Arrows" : "D-pad";
            var label = new System.Text.StringBuilder(4);
            for (int i = 0; i < 4; i++)
                if ((bits & (1 << i)) != 0) label.Append(ButtonGlyphs.Label(prefs, Directions[i], device));
            return label.ToString();
        }
    }
}
