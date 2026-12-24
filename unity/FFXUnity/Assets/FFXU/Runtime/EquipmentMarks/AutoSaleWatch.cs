// FFXU (lane B449, auto-sale-marks): the watch that marks remembered gear for sale when it arrives in g_Equipment.
#nullable enable
using System;

namespace FFXU.Runtime.EquipmentMarks
{
    /// <summary>What <see cref="AutoSaleWatch.Step"/> asks for next.</summary>
    public enum AutoSaleStep : byte
    {
        /// <summary>The setting is off or nothing is remembered: nothing is watched.</summary>
        Off,
        /// <summary>Waiting for the game to stand still, so the next table can be the baseline.</summary>
        Waiting,
        /// <summary>Watching, and the table is the one last seen.</summary>
        Unchanged,
        /// <summary>The table changed (or a baseline is due): fetch it and pass it to <see cref="AutoSaleWatch.Apply"/>.</summary>
        Changed,
    }

    /// <summary>How far the watch got.</summary>
    public enum AutoSaleState : byte
    {
        Off,
        Settling,
        Active,
    }

    /// <summary>
    /// Lane B449 (owner request 2026-12-16): gear the player marked for sale is remembered by its
    /// <see cref="GearFingerprint"/>; when gear like it appears in <c>g_Equipment</c> (200 slots x 22 bytes, the
    /// game's own records), it is marked for sale at once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The watch does not decode the table every frame. It sees one 64-bit stamp (the native table's generation and
    /// update) and compares it with the one before; only when it moves is the 4,400-byte table fetched and compared
    /// with the baseline, slot by slot. Nothing here allocates after construction.
    /// </para>
    /// <para>
    /// New gear is a piece the table holds more copies of than it did. A slot holds new gear when it was empty (not
    /// in use) and is now in use, and the table holds more of that piece than when it was last taken: every arrival
    /// but one, since the game puts new gear in the first free slot, and none from a list rebuilt or sorted, which
    /// writes a held piece where nothing stood without a copy gained. The one other path is the results gear exchange, when the
    /// inventory is full and a piece won takes a held piece's place: while the exchange is under way (the caller's
    /// <c>exchange</c> to <see cref="Apply"/>), a slot that comes to hold a piece where another stood is new gear if
    /// the table holds more copies of that piece than it did when the exchange began. A held piece swapped out and
    /// back in is not new gear.
    /// </para>
    /// <para>
    /// Any other slot that changes where it lies is never new gear: a piece customized or renamed there, an ability
    /// taken off it, a list moved up by a sale.
    /// </para>
    /// <para>
    /// A baseline is only taken after the game has stood still a few frames, and again after every load, new game or
    /// other change of save identity (the caller's <see cref="Reset"/>). A table that changes while the game is not
    /// still (a map or a scene loading, the title) or while a save or a load is under way is never compared: the watch
    /// waits again and takes a new baseline, so gear that a load brought is never taken for gear that arrived. More
    /// than <see cref="WholesaleSlots"/> slots changing at once is a new inventory, not arrivals.
    /// </para>
    /// </remarks>
    public sealed class AutoSaleWatch
    {
        /// <summary>Bytes of one <c>g_Equipment</c> record.</summary>
        public const int RecordBytes = 22;

        /// <summary>Slots in <c>g_Equipment</c>.</summary>
        public const int Slots = GearIdentity.MaxSlots;

        /// <summary>Bytes of the whole table.</summary>
        public const int TableBytes = RecordBytes * Slots;

        /// <summary>Quiet frames before a baseline is taken.</summary>
        public const int DefaultSettleTicks = 3;

        /// <summary>
        /// More changed slots than this between two looks is the whole table replaced (a save loaded, a new game):
        /// the new table becomes the baseline and nothing is marked.
        /// </summary>
        public const int WholesaleSlots = 24;

        /// <summary>The record's flag for a slot that is not counted as owned (<c>+3</c> bit 1).</summary>
        public const byte HiddenFlag = 0x02;

        /// <summary>Who wears a record nobody wears (<c>+6</c>).</summary>
        public const byte WornByNone = 0xff;

        // The bytes of a record that say which piece it holds: name, in use, owner, armour, slots, abilities.
        private static readonly byte[] PieceBytes =
        {
            0x0, 0x1, 0x2, 0x4, 0x5, 0xb, 0xe, 0xf, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15,
        };

        private readonly EquipmentMarksStore _store;
        private readonly byte[] _baseline = new byte[TableBytes];
        /// <summary>The table as it stood when the results gear exchange began.</summary>
        private readonly byte[] _exchangeRef = new byte[TableBytes];
        private readonly int[] _changed = new int[Slots];
        private readonly int[] _arrivals = new int[Slots];
        private readonly int[] _markedSlots = new int[Slots];
        private int _lastMarked;
        private bool _inExchange;

        private AutoSaleState _state;
        private ulong _stamp;
        private int _settle;
        private int _settleTicks = DefaultSettleTicks;
        private bool _hasBaseline;

        public AutoSaleWatch(EquipmentMarksStore store, int settleTicks = DefaultSettleTicks)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _settleTicks = Math.Max(1, settleTicks);
        }

        /// <summary>The store whose remembered list is watched.</summary>
        public EquipmentMarksStore Store => _store;

        /// <summary>The setting "Auto-mark gear for sale": while false, nothing is watched.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Quiet frames before a baseline is taken (at least 1).</summary>
        public int SettleTicks
        {
            get => _settleTicks;
            set => _settleTicks = Math.Max(1, value);
        }

        public AutoSaleState State => _state;

        /// <summary>The last stamp seen (0 while none was).</summary>
        public ulong Stamp => _stamp;

        /// <summary>Marks this watch has set so far.</summary>
        public int Marked { get; private set; }

        /// <summary>Tables taken as a new baseline without a look, for having too many changed slots.</summary>
        public int Resynced { get; private set; }

        /// <summary>
        /// Forgets the baseline and the stamp: the next tables are only a new baseline (after a load). An exchange
        /// under way is forgotten too: the next one is measured from the table as it then stands.
        /// </summary>
        public void Reset()
        {
            _state = AutoSaleState.Off;
            _settle = 0;
            _hasBaseline = false;
            _inExchange = false;
        }

        /// <summary>
        /// One frame. <paramref name="stamp"/> is the native table's stamp, 0 while none is kept.
        /// <paramref name="quiet"/> is true while the game is not loading a map or scene, not on the title and the
        /// save block is valid; <paramref name="saving"/> is true while the game's save or a load is running. A table
        /// that changes while either says the game is busy is never compared.
        /// </summary>
        public AutoSaleStep Step(ulong stamp, bool quiet, bool saving)
        {
            if (_store.Held)
            {
                Reset();
                return AutoSaleStep.Off;
            }
            if (!Enabled || _store.RememberedCount == 0)
            {
                _state = AutoSaleState.Off;
                _hasBaseline = false;
                return AutoSaleStep.Off;
            }
            bool changed = stamp != _stamp;
            if (changed) _stamp = stamp;

            switch (_state)
            {
                case AutoSaleState.Off:
                    _state = AutoSaleState.Settling;
                    _settle = 0;
                    _hasBaseline = false;
                    return AutoSaleStep.Waiting;

                case AutoSaleState.Settling:
                    // The game must stand still: no table change, no load, a stamp to go by.
                    if (stamp == 0 || !quiet || changed)
                    {
                        _settle = 0;
                        return AutoSaleStep.Waiting;
                    }
                    if (++_settle < SettleTicks) return AutoSaleStep.Waiting;
                    _state = AutoSaleState.Active;
                    return AutoSaleStep.Changed;

                default:
                    if (!changed) return AutoSaleStep.Unchanged;
                    // A table rewritten under a save, a load, a room change or the title is not gear arriving: it is
                    // never compared, and the next table taken after the game stands still is only a new baseline.
                    if (saving || !quiet)
                    {
                        _state = AutoSaleState.Settling;
                        _settle = 0;
                        _hasBaseline = false;
                        return AutoSaleStep.Waiting;
                    }
                    return AutoSaleStep.Changed;
            }
        }

        /// <summary>
        /// The table behind <paramref name="stamp"/> (the native copy, 4,400 bytes). The first table after a reset
        /// is only the baseline; a later one is compared with it and remembered gear that arrived is marked for
        /// sale. Returns how many pieces were marked. <paramref name="exchange"/> is true while the results gear
        /// exchange is under way, the one time a piece may arrive where another stood (see the class remarks).
        /// </summary>
        public int Apply(byte[] table, ulong stamp, bool exchange = false)
        {
            if (_store.Held)
            {
                Reset(); // lane B601: the table may be another player's
                return 0;
            }
            _stamp = stamp;
            if (table == null || table.Length < TableBytes) return 0;
            if (!exchange)
            {
                _inExchange = false;
            }
            else if (!_inExchange)
            {
                // The exchange begins: what was held before it is what new gear is measured against.
                if (_hasBaseline) Buffer.BlockCopy(_baseline, 0, _exchangeRef, 0, TableBytes);
                else Buffer.BlockCopy(table, 0, _exchangeRef, 0, TableBytes);
                _inExchange = true;
            }

            int changed = 0;
            for (int i = 0; i < Slots; i++)
            {
                int o = i * RecordBytes;
                if (!SamePiece(_baseline, o, table, o)) _changed[changed++] = i;
            }

            _lastMarked = 0;
            if (!_hasBaseline || changed == 0 || changed > WholesaleSlots)
            {
                if (_hasBaseline && changed > WholesaleSlots) Resynced++;
                Take(table);
                return 0;
            }

            int arrivals = 0;
            for (int c = 0; c < changed; c++)
            {
                int i = _changed[c];
                int o = i * RecordBytes;
                if (table[o + 2] == 0) continue;   // sold, dropped or swapped out: never new gear
                // New gear is a piece the table holds more of than before: for a free slot, than when the table was
                // last taken; where another stood, than when the exchange began, and then only in an exchange. A
                // list rebuilt or sorted writes a held piece where nothing stood without a copy gained.
                if (!Gained(table, o, _baseline)) continue;
                if (_baseline[o + 2] == 0 || _inExchange && Gained(table, o, _exchangeRef)) _arrivals[arrivals++] = i;
            }

            int marked = 0;
            if (arrivals > 0)
            {
                _store.BeginBatch();
                try
                {
                    for (int a = 0; a < arrivals; a++)
                    {
                        int i = _arrivals[a];
                        int o = i * RecordBytes;
                        // Never a slot the game does not count as owned, and never gear anybody wears.
                        if ((table[o + 3] & HiddenFlag) != 0 || table[o + 6] != WornByNone) continue;
                        var fp = GearFingerprint.FromTableRecord(new ReadOnlySpan<byte>(table, o, RecordBytes));
                        if (!_store.IsRemembered(fp)) continue;
                        var id = new GearIdentity((ushort)i, fp);
                        // Already marked (a favourite, or for sale already): left alone.
                        if (_store.GetMark(in id) != EquipmentMark.None) continue;
                        if (_store.SetMark(in id, EquipmentMark.ForSale, EquipmentMarkReason.Auto) == EquipmentMark.ForSale)
                        {
                            marked++;
                            if (_lastMarked < _markedSlots.Length) _markedSlots[_lastMarked++] = i;
                        }
                    }
                }
                finally
                {
                    _store.EndBatch();
                }
            }

            Take(table);
            Marked += marked;
            return marked;
        }

        /// <summary>
        /// The slots the last <see cref="Apply"/> that marked anything marked, with each record's name id, for a
        /// log line ("slot 12 (name 0x21), slot 40 (name 0x30)"); empty when it marked nothing.
        /// </summary>
        public string DescribeLast(byte[] table)
        {
            if (_lastMarked == 0 || table == null) return "";
            var sb = new System.Text.StringBuilder(_lastMarked * 18);
            for (int k = 0; k < _lastMarked; k++)
            {
                int o = _markedSlots[k] * RecordBytes;
                if (k > 0) sb.Append(", ");
                sb.Append("slot ").Append(_markedSlots[k]).Append(" (name 0x")
                    .Append((table[o] | table[o + 1] << 8).ToString("x4", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(')');
            }
            return sb.ToString();
        }

        private void Take(byte[] table)
        {
            Buffer.BlockCopy(table, 0, _baseline, 0, TableBytes);
            _hasBaseline = true;
        }

        /// <summary>
        /// Whether <paramref name="table"/> holds more in-use copies of the piece now at <paramref name="o"/> (a
        /// record's offset in it: the piece that came in) than <paramref name="before"/> does. Both counts go by that
        /// piece: the one that stood there has left, and may have been one of a pair.
        /// </summary>
        private static bool Gained(byte[] table, int o, byte[] before)
        {
            int now = 0, was = 0;
            for (int i = 0; i < Slots; i++)
            {
                int p = i * RecordBytes;
                if (table[p + 2] != 0 && SamePiece(table, o, table, p)) now++;
                if (before[p + 2] != 0 && SamePiece(table, o, before, p)) was++;
            }
            return now > was;
        }

        /// <summary>Whether the two records hold the same piece (who wears it and its stats do not count).</summary>
        private static bool SamePiece(byte[] a, int oa, byte[] b, int ob)
        {
            for (int k = 0; k < PieceBytes.Length; k++)
            {
                int d = PieceBytes[k];
                if (a[oa + d] != b[ob + d]) return false;
            }
            return true;
        }
    }
}
