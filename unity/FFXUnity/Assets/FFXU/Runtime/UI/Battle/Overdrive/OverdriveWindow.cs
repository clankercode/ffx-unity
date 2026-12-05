#nullable enable
using System;
using System.Globalization;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// The Overdrive mini-game's window of one update, as the native library reads it from the game's own records
    /// ("FXOD", <c>native/include/ffx_unity_battle.h</c>, <c>docs/formats/overdrive.md</c>). The game reads the
    /// player's presses and applies the result itself; FFXU only draws from this.
    /// </summary>
    internal sealed class OverdriveWindow
    {
        internal const int Bytes = 128, Sequence = 16;
        internal const byte None = 0, Swordplay = 1, Bushido = 2, Fury = 3;
        /// <summary>Swordplay's states (<c>TOBtlCtrlTidusLimitWindow</c>): the bar runs in 4, 5..6 a hit, 7..8 time up.</summary>
        internal const short Running = 4, Hit = 5, HitScene = 6, TimeUp = 7, Closing = 8, Last = 10;

        internal uint Update;
        internal byte Kind;
        internal short State;
        internal byte Timer;
        internal float Limit, Left, Shown;
        internal short Start, Y, Length, ZoneFirst, ZoneLast, ZoneWidth, Marker, Step;
        internal byte Result;
        /// <summary>Bushido: the buttons to press (pad bits), how many, and how many are pressed so far.</summary>
        internal readonly ushort[] Buttons = new ushort[Sequence];
        internal int ButtonCount, ButtonsDone;
        /// <summary>Fury: the gauge and its full width, the presses, the level (hits), the directions so far (4 right,
        /// 5 down, 6 left, 7 up) and whether the stick (not the keyboard) drives it.</summary>
        internal short Gauge, GaugeWidth;
        internal int Presses, Level, DirCount;
        internal bool Stick;
        internal readonly byte[] Dirs = new byte[Sequence];

        internal bool Open => Kind != None;

        /// <summary>Reads an "FXOD" record; false (and closed) for anything else.</summary>
        internal bool Parse(byte[] b, int length)
        {
            Kind = None;
            if (length < Bytes || b.Length < Bytes || b[0] != (byte)'F' || b[1] != (byte)'X' || b[2] != (byte)'O' || b[3] != (byte)'D')
                return false;
            if (BitConverter.ToUInt16(b, 4) != 2 || BitConverter.ToUInt16(b, 6) < Bytes) return false;
            Update = BitConverter.ToUInt32(b, 8);
            Kind = b[12];
            Timer = b[13];
            State = BitConverter.ToInt16(b, 14);
            Limit = BitConverter.ToSingle(b, 16);
            Left = BitConverter.ToSingle(b, 20);
            Shown = BitConverter.ToSingle(b, 24);
            Start = BitConverter.ToInt16(b, 28);
            Y = BitConverter.ToInt16(b, 30);
            Length = BitConverter.ToInt16(b, 32);
            ZoneFirst = BitConverter.ToInt16(b, 34);
            ZoneLast = BitConverter.ToInt16(b, 36);
            ZoneWidth = BitConverter.ToInt16(b, 38);
            Marker = BitConverter.ToInt16(b, 40);
            Step = BitConverter.ToInt16(b, 42);
            Result = b[44];
            ButtonCount = Math.Min((int)b[45], Sequence);
            ButtonsDone = BitConverter.ToInt16(b, 46);
            for (int k = 0; k < Sequence; k++) Buttons[k] = BitConverter.ToUInt16(b, 48 + 2 * k);
            Gauge = BitConverter.ToInt16(b, 80);
            GaugeWidth = BitConverter.ToInt16(b, 82);
            Presses = b[84]; Level = b[85]; DirCount = Math.Min((int)b[86], Sequence); Stick = b[87] != 0;
            Array.Copy(b, 88, Dirs, 0, Sequence);
            return true;
        }

        internal void Close() => Kind = None;

        /// <summary>The game's shown time in hundredths (its flicker included; 0 for anything not a time), so a view
        /// formats it only when it changes.</summary>
        internal int ShownHundredths => Shown > 0 && Shown < 1000 ? (int)Math.Round(Shown * 100) : 0;

        /// <summary>A time in hundredths as the screens show it ("2.53", whatever the system's culture).</summary>
        internal static string TimeText(int hundredths) => (hundredths / 100.0).ToString("0.00", CultureInfo.InvariantCulture);

        /// <summary>A Bushido button's name as the player knows it (the game's pad bits). Only glyphs the UI font (Lato)
        /// has: × for cross and Δ for triangle (it has no ✕ or △).</summary>
        internal static string ButtonName(ushort bits) => bits switch
        {
            0x1000 => "↑", 0x2000 => "→", 0x4000 => "↓", 0x8000 => "←",
            0x0004 => "L1", 0x0008 => "R1", 0x0001 => "L2", 0x0002 => "R2",
            0x0010 => "Δ", 0x0020 => "○", 0x0040 => "×", 0x0080 => "□",
            _ => "?",
        };

        /// <summary>The game's key for a pad bit (its default bindings; harness.md "Input facts"), 0 for none.</summary>
        internal static int KeyOf(ushort bits) => bits switch
        {
            0x1000 => 0xc8, 0x2000 => 0xcd, 0x4000 => 0xd0, 0x8000 => 0xcb,
            0x0004 => 0x1f, 0x0008 => 0x20, 0x0001 => 0xc9, 0x0002 => 0xd1,
            0x0010 => 0x2f, 0x0020 => 0x2e, 0x0040 => 0x2d, 0x0080 => 0x2c,
            _ => 0,
        };

        /// <summary>
        /// The game button of a Bushido pad bit (for <see cref="Text.ButtonGlyphs"/>: the prompt shows what the player
        /// presses on the device in use, with their bindings); null for none.
        /// </summary>
        internal static Text.GameButton? ButtonOf(ushort bits) => bits switch
        {
            0x1000 => Text.GameButton.Up, 0x2000 => Text.GameButton.Right, 0x4000 => Text.GameButton.Down, 0x8000 => Text.GameButton.Left,
            0x0004 => Text.GameButton.L1, 0x0008 => Text.GameButton.R1, 0x0001 => Text.GameButton.L2, 0x0002 => Text.GameButton.R2,
            0x0010 => Text.GameButton.Triangle, 0x0020 => Text.GameButton.Circle, 0x0040 => Text.GameButton.Cross, 0x0080 => Text.GameButton.Square,
            _ => null,
        };

        /// <summary>A Bushido button's prompt: the device's own label (<see cref="Text.ButtonGlyphs.Label(Text.GameButton)"/>), or its PS2 name.</summary>
        internal static string Prompt(ushort bits) => ButtonOf(bits) is { } b ? Text.ButtonGlyphs.Label(b) : ButtonName(bits);

        /// <summary>A share (0..1) of the way along Swordplay's bar, clamped to it; 0 for a bar of no length.</summary>
        internal float Along(float point) => Length <= 0 ? 0 : Math.Max(0, Math.Min(1, (point - Start) / Length));

        /// <summary>
        /// Where the marker is drawn between two updates' positions, <paramref name="t"/> (0..1) of the way from the
        /// earlier to the later, as the world between its two snapshots. The game moves it by its step each time its
        /// window runs, which is once or (catching up) twice an update; a longer move is a miss putting it back at the
        /// start, drawn there at once.
        /// </summary>
        internal static float Between(int earlier, int later, int step, float t)
        {
            if (Math.Abs(later - earlier) > 2 * Math.Abs(step)) return later;
            return earlier + (later - earlier) * Math.Max(0, Math.Min(1, t));
        }

        /// <summary>Whether a press read at the marker's position <paramref name="at"/> would hit: the game's own test.</summary>
        internal bool InZone(int at) => ZoneFirst <= at && at <= ZoneLast;

        /// <summary>
        /// The marker <paramref name="updates"/> updates on, stepped and bounced as the game does (for the self-check,
        /// which presses ahead of the update that reads the press).
        /// </summary>
        internal static int Ahead(int marker, int step, int start, int length, int updates)
        {
            int p = marker, s = step;
            for (int i = 0; i < updates; i++)
            {
                p += s;
                if (p > length + start) { p = 2 * (length + start) - p; s = -s; }
                if (p < start) { p = 2 * start - p; s = -s; }
            }
            return p;
        }
    }
}
