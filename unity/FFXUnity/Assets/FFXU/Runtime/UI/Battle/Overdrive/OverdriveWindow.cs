#nullable enable
using System;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// The Overdrive mini-game's window of one update, as the native library reads it from the game's own records
    /// ("FXOD", <c>native/include/ffx_unity_battle.h</c>, <c>docs/formats/overdrive.md</c>). The game reads the
    /// player's presses and applies the result itself; FFXU only draws from this.
    /// </summary>
    internal sealed class OverdriveWindow
    {
        internal const int Bytes = 64;
        internal const byte None = 0, Swordplay = 1;
        /// <summary>Swordplay's states (<c>TOBtlCtrlTidusLimitWindow</c>): the bar runs in 4, 5..6 a hit, 7..8 time up.</summary>
        internal const short Running = 4, Hit = 5, HitScene = 6, TimeUp = 7, Closing = 8, Last = 10;

        internal uint Update;
        internal byte Kind;
        internal short State;
        internal byte Timer;
        internal float Limit, Left, Shown;
        internal short Start, Y, Length, ZoneFirst, ZoneLast, ZoneWidth, Marker, Step;
        internal byte Result;

        internal bool Open => Kind != None;

        /// <summary>Reads an "FXOD" record; false (and closed) for anything else.</summary>
        internal bool Parse(byte[] b, int length)
        {
            Kind = None;
            if (length < Bytes || b.Length < Bytes || b[0] != (byte)'F' || b[1] != (byte)'X' || b[2] != (byte)'O' || b[3] != (byte)'D')
                return false;
            if (BitConverter.ToUInt16(b, 4) != 1 || BitConverter.ToUInt16(b, 6) < Bytes) return false;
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
            return true;
        }

        internal void Close() => Kind = None;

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
