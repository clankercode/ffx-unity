// FFXU (lane B572, airship-map-fixes, item 5): the destination the player is looking at on FFXU's airship screen
// (Glass or Minimal), for mods. While our screen is up, the board holds the game's hidden list cursor still where the
// list opened, so the game's NavMap record (B400's ffxu_completion_navmap, which ffxu.progress.navmap() reads) names
// that row, not the one under our cursor. The screen publishes its cursor here each time it moves and clears it when
// it shuts; ModRuntime.ReadNavMap lays it over the game's record, so navmap() keeps its meaning ("the destination the
// player is looking at") in every look. "The game's" list never publishes, so there the game's own cursor stands.
// The board's own lock-step keeps reading the game's record untouched (AirshipMapBoardHost.ReadGame).
#nullable enable
using System;

namespace FFXU.Runtime.AirshipMap
{
    internal static class AirshipMapSelection
    {
        /// <summary>True while FFXU's screen is open and has a row under its cursor.</summary>
        internal static bool Active { get; private set; }

        /// <summary>The row under the cursor, the list's last row, its destination id (1..26).</summary>
        internal static int Row { get; private set; }

        internal static int LastRow { get; private set; }

        internal static int DestId { get; private set; }

        /// <summary>The screen's list window: its first row and how many it shows; <see cref="Visible"/> 0 when not said.</summary>
        internal static int Top { get; private set; }

        internal static int Visible { get; private set; }

        /// <summary>The screen's cursor is on <paramref name="row"/> of a list of <paramref name="count"/> rows, naming
        /// destination <paramref name="destId"/>. A row or id out of range clears instead (no half-true answer).</summary>
        internal static void Publish(int row, int count, int destId, int top = 0, int visible = 0)
        {
            if (row < 0 || row >= count || destId < 1 || destId > NavMapDestinations.Count)
            {
                Clear();
                return;
            }
            Active = true;
            Row = row;
            LastRow = count - 1;
            DestId = destId;
            Top = Math.Max(0, top);
            Visible = Math.Max(0, visible);
        }

        internal static void Clear()
        {
            Active = false;
            Row = LastRow = DestId = Top = Visible = 0;
        }

        /// <summary>
        /// Lays the published selection over a game record that is ACTIVE (u32 @0 non-zero): row @4, last row @8,
        /// destination @12 and its landing map @16. A shut record, a short one or no selection leaves it as the game
        /// wrote it. True when the record was changed.
        /// </summary>
        internal static bool Overlay(byte[]? record)
        {
            if (!Active || record == null || record.Length < NavMapRead.RecordBytes) return false;
            if (BitConverter.ToUInt32(record, 0) == 0) return false;
            Write(record, 4, Row);
            Write(record, 8, LastRow);
            Write(record, 12, DestId);
            Write(record, 16, NavMapDestinations.Map(DestId));
            return true;
        }

        private static void Write(byte[] b, int at, int v)
        {
            b[at] = (byte)v;
            b[at + 1] = (byte)(v >> 8);
            b[at + 2] = (byte)(v >> 16);
            b[at + 3] = (byte)(v >> 24);
        }
    }
}
