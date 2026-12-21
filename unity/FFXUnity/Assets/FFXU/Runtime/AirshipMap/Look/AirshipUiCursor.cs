// FFXU (lane B463b round 2, airship-map-design): the airship screen's one cursor. The mouse (hover a list row or a
// place on the map, click, wheel) and the keys (up/down, confirm, back on keyboard and pad) all move this same cursor,
// so whichever the player last used, the other carries on from where it is. Pure state: the screen feeds it events
// and reads it back, so every rule here is tested without a panel or a game.
#nullable enable
using System;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal sealed class AirshipUiCursor
    {
        /// <summary>The list's row count.</summary>
        public int Count { get; private set; }
        /// <summary>The rows the list shows at once.</summary>
        public int Visible { get; private set; }
        /// <summary>The row under the cursor (0..Count-1; 0 for an empty list).</summary>
        public int Index { get; private set; }
        /// <summary>The first row shown.</summary>
        public int Top { get; private set; }
        /// <summary>The row the player chose (confirm or click), -1 while none.</summary>
        public int Chosen { get; private set; } = -1;
        /// <summary>The rows kept between the cursor and the list's edge while it scrolls (the next row stays in view).</summary>
        public int Margin { get; }

        /// <summary>Counts every change, so a view redraws only when this moved on.</summary>
        public int Version { get; private set; }

        public AirshipUiCursor(int count, int visible, int margin = 1)
        {
            Margin = Math.Max(0, margin);
            Reset(count, visible);
        }

        public void Reset(int count, int visible)
        {
            Count = Math.Max(0, count);
            Visible = Math.Max(1, visible);
            Index = 0;
            Top = 0;
            Chosen = -1;
            Version++;
        }

        /// <summary>True when the last <see cref="Step"/> went round the end (top to bottom or bottom to top): a held
        /// key's repeat pauses there for a beat (<see cref="AirshipUiRepeat.Pause"/>).</summary>
        public bool LastStepWrapped { get; private set; }

        /// <summary>Up (-1) or down (+1) from the keys or the pad, held keys repeating. The list wraps both ways (lane
        /// B572: up on the first row goes to the last, down on the last to the first); a list longer than the view
        /// scrolls so the cursor keeps <see cref="Margin"/> rows of room. False when nothing moved (a one-row list, or a
        /// choice is being flown).</summary>
        public bool Step(int delta) => Move(delta, wrap: true);

        /// <summary>The mouse wheel: scrolls the list view (<see cref="Top"/>) by <paramref name="notches"/> rows
        /// (<paramref name="notches"/> &gt; 0 is down) without changing <see cref="Index"/>. Stops at the list's ends:
        /// a spun wheel never wraps the list.</summary>
        public bool Wheel(int notches)
        {
            if (Count == 0 || Chosen >= 0 || notches == 0) return false;
            int maxTop = Math.Max(0, Count - Visible);
            int nextTop = Clamp(Top + notches, 0, maxTop);
            if (nextTop == Top) return false;
            Top = nextTop;
            Version++;
            return true;
        }

        private bool Move(int delta, bool wrap)
        {
            LastStepWrapped = false;
            if (Count == 0 || Chosen >= 0 || delta == 0) return false;
            int next = Index + Math.Sign(delta);
            if (next < 0 || next >= Count)
            {
                if (!wrap) return false;
                next = next < 0 ? Count - 1 : 0;
                LastStepWrapped = next != Index;
            }
            if (next == Index) return false;
            Index = next;
            Follow();
            Version++;
            return true;
        }

        /// <summary>The mouse is over row <paramref name="row"/> (in the list, or the row's place on the map). Moves
        /// the cursor there without scrolling: a row shown in the list is already in view, and a place hovered on the
        /// map scrolls the list only as far as needed to show its row.</summary>
        public bool Hover(int row)
        {
            if (Chosen >= 0 || (uint)row >= (uint)Count || row == Index) return false;
            Index = row;
            if (Index < Top || Index >= Top + Visible) Follow();
            Version++;
            return true;
        }

        /// <summary>Puts the cursor on <paramref name="row"/> with nothing chosen, the list scrolled to show it (the
        /// screen opening on the game's own cursor). False when the row is not in the list.</summary>
        public bool Place(int row)
        {
            if ((uint)row >= (uint)Count) return false;
            Index = row;
            Chosen = -1;
            Follow();
            Version++;
            return true;
        }

        /// <summary>Confirm (key, pad, or a click on row <paramref name="row"/>; -1 for the cursor's row). Returns the
        /// chosen row, or -1 when nothing could be chosen.</summary>
        public int Confirm(int row = -1)
        {
            if (Count == 0 || Chosen >= 0) return -1;
            if (row >= 0)
            {
                if (row >= Count) return -1;
                Index = row;
                Follow();
            }
            Chosen = Index;
            Version++;
            return Chosen;
        }

        /// <summary>The confirm key or pad button: chooses the cursor's row, or on a chosen row answers it to fly
        /// there. Returns the row to fly to, or -1.</summary>
        public int Press()
        {
            if (Chosen >= 0) return Chosen;
            Confirm();
            return -1;
        }

        /// <summary>A click on row <paramref name="row"/> (in the list or its place on the map): chooses it (moving a
        /// choice in flight to it), or on the chosen row answers it to fly there. Returns the row to fly to, or -1.</summary>
        public int Click(int row)
        {
            if ((uint)row >= (uint)Count) return -1;
            if (Chosen == row) return row;
            if (Chosen >= 0) Back();
            Confirm(row);
            return -1;
        }

        /// <summary>Back: un-choose a choice still in flight, else leave the screen (true: the screen should close).</summary>
        public bool Back()
        {
            if (Chosen >= 0)
            {
                Chosen = -1;
                Version++;
                return false;
            }
            return true;
        }

        /// <summary>Scrolls so the cursor has <see cref="Margin"/> rows of room on both sides where the list allows.</summary>
        private void Follow()
        {
            int maxTop = Math.Max(0, Count - Visible);
            int margin = Math.Min(Margin, Math.Max(0, (Visible - 1) / 2));
            if (Index - margin < Top) Top = Index - margin;
            else if (Index + margin > Top + Visible - 1) Top = Index + margin - Visible + 1;
            Top = Clamp(Top, 0, maxTop);
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
    }

    /// <summary>A held key's repeats: the first press at once, then after a pause, then steadily (the game's own lists
    /// feel); a wrap round the list's end pauses again (<see cref="Pause"/>).</summary>
    internal struct AirshipUiRepeat
    {
        public const float FirstDelay = 0.36f, Interval = 0.085f;
        private int _dir;
        private float _next;

        /// <summary>The step to take this frame for the held direction <paramref name="dir"/> (-1, 0, +1) at
        /// <paramref name="now"/>: the direction on a fresh press or when a repeat is due, else 0.</summary>
        public int Update(int dir, float now)
        {
            if (dir == 0) { _dir = 0; return 0; }
            if (dir != _dir) { _dir = dir; _next = now + FirstDelay; return dir; }
            if (now >= _next) { _next += Interval; if (_next < now) _next = now + Interval; return dir; }
            return 0;
        }

        /// <summary>Lane B572: the step just taken went round the list's end, so a held key waits a full
        /// <see cref="FirstDelay"/> before it repeats again (it never spins past the wrap).</summary>
        public void Pause(float now)
        {
            if (_dir != 0) _next = now + FirstDelay;
        }
    }
}
