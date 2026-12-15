// FFXU (lane B196, aeon-tutorial): the Aeons and Customize sections and every other option slot, decoded.
#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>One of the game's windows a section waits on (<c>g_TkMenuWindows</c>, see the header).</summary>
    public struct ExtraMenusWindow
    {
        public bool Present;
        /// <summary>The window's answer (<c>+0x45</c>): 0 waiting, &gt;0 picked, &lt;0 cancelled.</summary>
        public sbyte Answer;
        public ushort Rows;
        public short First;
        public short Cursor;
        public uint State;
    }

    /// <summary>One list row: a growth or customize ability (<see cref="FlagItem"/>), or a piece of gear (<see cref="FlagGear"/>).</summary>
    public struct ExtraMenusRow
    {
        public const byte FlagItem = 0x01;
        public const byte FlagGear = 0x02;

        /// <summary>Growth/ability rows: kinds the game draws as learnable (4 / 0xb).</summary>
        public const byte GrowLearnable = 4, GrowLearnt = 5, GrowLocked = 6, GrowShort = 7;
        public const byte KaizouUsable = 0xb, KaizouSame = 0xc, KaizouShort = 0xe, KaizouBlocked = 0xf, KaizouNoSlot = 0x10;

        /// <summary>The command or ability id (kernel), or the gear's save index.</summary>
        public ushort Id;
        public byte Kind;
        public byte Value;
        /// <summary>The item the row costs and how many (<see cref="FlagItem"/>).</summary>
        public ushort Item;
        public byte Need;
        public byte Flags;
        /// <summary>The gear's name record (<see cref="FlagGear"/>): name id, owner, kana.</summary>
        public ushort GearName;
        public byte GearCharacter;
        public byte GearKana;

        public bool HasItem => (Flags & FlagItem) != 0;
        public bool IsGear => (Flags & FlagGear) != 0;
        /// <summary>The gear's record key for <see cref="Interop.FfxGame.WeaponName"/>, or -1.</summary>
        public long GearRecord => IsGear ? GearName | (long)GearCharacter << 16 | (long)(GearKana != 0 ? 1 : 0) << 24 : -1;
    }

    /// <summary>Lane B211: one aeon stat as the stat window draws it and <c>MenuSummon_GrowInfo</c> prices it.</summary>
    public struct ExtraMenusStat
    {
        public const byte FlagGrows = 0x01, FlagKnown = 0x02;
        public uint Value;
        public uint Limit;
        /// <summary>The sphere it takes, how many (1..99), the rise, and how many the party has (at most 255).</summary>
        public ushort Item;
        public byte Need;
        public byte Rise;
        public byte Owned;
        public byte Flags;
        /// <summary>Below its limit.</summary>
        public bool Grows => (Flags & FlagGrows) != 0;
        /// <summary>The price was read (<see cref="Item"/>, <see cref="Need"/>).</summary>
        public bool Known => (Flags & FlagKnown) != 0;
        public bool Enough => Known && Owned >= Need;
    }

    /// <summary>Lane B211/B410: a row's extra: a gear row's abilities, slots, owner, wearer, flags and sell price; an ability row's items owned.</summary>
    public struct ExtraMenusRowExt
    {
        public const ushort NoAbility = 0xff;
        public const uint SellUnknown = 0xffff_ffff;
        public ushort A0, A1, A2, A3;
        public byte Slots;
        public byte EquippedBy;
        public byte GearFlags;
        public byte Owned;
        public byte OwnerChr;
        public uint SellPrice;

        public bool IsEquipped => EquippedBy != 0xff;
        public bool SellKnown => SellPrice != SellUnknown;

        public ushort Ability(int i) => i switch { 0 => A0, 1 => A1, 2 => A2, 3 => A3, _ => NoAbility };

        /// <summary>
        /// A piece the game won't customise, as <c>MenuEquip_IsSelectable(id, 0)</c> reads it: record flag 2, flags 4
        /// or 8 (the celestial weapons), or no empty slot. The game answers its click with a notice.
        /// </summary>
        public bool CustomizeRefused
        {
            get
            {
                if ((GearFlags & 0xe) != 0) return true;
                int used = 0;
                for (int i = 0; i < 4; i++) { ushort a = Ability(i); if (a != NoAbility && a != 0) used++; }
                return used >= Slots;
            }
        }
        /// <summary>Abilities set (each slot not <see cref="NoAbility"/>).</summary>
        public int Filled
        {
            get
            {
                int n = 0;
                for (int i = 0; i < 4; i++) if (Ability(i) != NoAbility && Ability(i) != 0) n++;
                return n;
            }
        }
        public static ExtraMenusRowExt Empty => new ExtraMenusRowExt
            { A0 = NoAbility, A1 = NoAbility, A2 = NoAbility, A3 = NoAbility, EquippedBy = 0xff, OwnerChr = 0xff, SellPrice = SellUnknown };
    }

    /// <summary>
    /// Decoded read-only snapshot of the Triangle menu's slots without another reader (<c>"FXXM"</c> v2, lanes B196/B211):
    /// Aeons (slot 7), Customize (slot 9) and the rest, plus the story tutorial (slot 0x16) that opens them. Matches
    /// <c>native/include/ffx_unity_extra_menus.h</c>. Parses in place; no allocation after construction.
    /// </summary>
    public sealed class ExtraMenusState
    {
        public const ushort WireVersion = 3;
        public const int HeaderBytes = 104;
        public const int HelpBytes = 128;
        public const int Labels = 16;
        public const int LabelBytes = 32;
        public const int RowBytes = 12;
        public const int MaxRows = 64;
        public const int Windows = 4;
        /// <summary>Version 1's part (1512 bytes), then lane B211's blocks (see the header).</summary>
        public const int V1Bytes = HeaderBytes + HelpBytes + Labels * LabelBytes + RowBytes * MaxRows;
        public const int ExtAeon = V1Bytes;
        public const int ExtStats = ExtAeon + 24;
        public const int StatBytes = 16;
        public const int MaxCommands = 32;
        public const int MaxOverdrives = 16;
        public const int ExtCommands = ExtStats + 10 * StatBytes;
        public const int ExtRows = ExtCommands + 2 * (MaxCommands + MaxOverdrives);
        public const int RowExtBytes = 20;
        public const int ExtGear = ExtRows + RowExtBytes * MaxRows;
        public const int ExtDialog = ExtGear + 28;
        public const int DialogText = 128;
        public const int DialogLabel = 32;
        public const int WireBytes = ExtDialog + 8 + DialogText + 2 * DialogLabel;

        public const ushort FlagOpen = 0x01;
        public const ushort FlagTutorial = 0x02;
        public const ushort FlagKana = 0x04;

        public const byte FocusOther = 0;
        public const byte FocusAeonCommands = 1;
        public const byte FocusAeonStatus = 2;
        public const byte FocusAeonGrowth = 3;
        public const byte FocusAeonStats = 4;
        public const byte FocusCustomizeGear = 5;
        public const byte FocusCustomizeList = 6;
        public const byte FocusAeonList = 7;

        /// <summary>The slots the record names (the game's menu slot numbers, <c>MainMask</c> bits).</summary>
        public const int SlotAeons = 7;
        public const int SlotCustomize = 9;
        public const int SlotTutorial = 0x16;

        /// <summary>Label indices: the 3 aeon command rows, the 10 stat names, the aeon's two command-list captions.</summary>
        public const int LabelCommands = 0;
        public const int LabelStats = 3;
        public const int LabelCommandList = 13;
        public const int LabelOverdriveList = 14;
        public const int Stats = 10;

        /// <summary>Aeon command kinds (<c>0x0186a5b0</c>).</summary>
        public const byte CommandStatus = 0, CommandGrowth = 1, CommandStats = 2;

        /// <summary>
        /// The game refuses the growth-items row (buzzer, no view) for an aeon past id 13 (Yojimbo and the Magus
        /// Sisters), as <c>TkMenuCtrlSummon</c> state 13 does; its plates draw greyed on that row.
        /// </summary>
        public static bool CommandRefused(byte kind, byte aeon) => kind == CommandGrowth && aeon != 0xff && aeon > 13;

        public uint Update;
        public ushort Flags;
        public byte Slot;
        public byte Focus;
        public uint Ctrl;
        public uint MainMask;
        public int TutoChoice = -1;
        public uint TutoCtrl;
        public byte Aeon = 0xff;
        public byte AeonCount;
        public byte AeonPos;
        public byte CommandCount;
        public readonly byte[] CommandKinds = new byte[3];
        public uint GrowMask;
        public uint AffordMask;
        public readonly ExtraMenusWindow[] Window = new ExtraMenusWindow[Windows];
        public byte HelpLength;
        public int RowCount;
        public byte LabelCount;
        public ushort RowBase;
        public readonly byte[] Help = new byte[HelpBytes];
        /// <summary>Each label's game-text bytes (up to the first 0) and its length.</summary>
        public readonly byte[][] Label = new byte[Labels][];
        public readonly int[] LabelLength = new int[Labels];
        public readonly ExtraMenusRow[] Rows = new ExtraMenusRow[MaxRows];

        // lane B211 (version 2)
        /// <summary>The aeon's model id (<c>MsGetChrID</c>'s table), 0 unknown.</summary>
        public ushort AeonModel;
        /// <summary>The customise state (<c>0x0186aa68</c>): 2 the gear list, 7 the ability list, 0xc its yes/no.</summary>
        public byte KaizouState;
        public byte CommandIdCount;
        public byte OverdriveIdCount;
        /// <summary>The aeons listed (<see cref="AeonCount"/> of them).</summary>
        public readonly byte[] Roster = new byte[16];
        public readonly ExtraMenusStat[] StatInfo = new ExtraMenusStat[Stats];
        public readonly ushort[] CommandIds = new ushort[MaxCommands];
        public readonly ushort[] OverdriveIds = new ushort[MaxOverdrives];
        public readonly ExtraMenusRowExt[] RowExt = new ExtraMenusRowExt[MaxRows];
        /// <summary>The piece the customise lists are for (the gear list's cursor row).</summary>
        public bool GearValid;
        public byte GearKind;
        public ushort GearId;
        public ushort GearName;
        public byte GearCharacter;
        public byte GearKana;
        public ExtraMenusRowExt GearExt;
        /// <summary>The game's yes/no (or notice) window while the section waits on it.</summary>
        public bool DialogPresent;
        public bool DialogChoices;
        public byte DialogState;
        public short DialogCursor;
        public readonly byte[] DialogTextBytes = new byte[DialogText];
        public int DialogTextLength;
        public readonly byte[] DialogYes = new byte[DialogLabel];
        public int DialogYesLength;
        public readonly byte[] DialogNo = new byte[DialogLabel];
        public int DialogNoLength;

        /// <summary>The piece's name record key for <see cref="Interop.FfxGame.WeaponName"/>, or -1.</summary>
        public long GearRecord => GearValid ? GearName | (long)GearCharacter << 16 | (long)(GearKana != 0 ? 1 : 0) << 24 : -1;

        public ExtraMenusState()
        {
            for (int i = 0; i < Labels; i++) Label[i] = new byte[LabelBytes];
            Clear();
        }

        public bool Open => (Flags & FlagOpen) != 0;
        public bool Tutorial => (Flags & FlagTutorial) != 0;
        public bool Kana => (Flags & FlagKana) != 0;

        public void Clear()
        {
            Update = 0; Flags = 0; Slot = 0; Focus = 0; Ctrl = 0; MainMask = 0; TutoChoice = -1; TutoCtrl = 0;
            Aeon = 0xff; AeonCount = 0; AeonPos = 0; CommandCount = 0; GrowMask = 0; AffordMask = 0;
            HelpLength = 0; RowCount = 0; LabelCount = 0; RowBase = 0;
            for (int i = 0; i < 3; i++) CommandKinds[i] = 0xff;
            Array.Clear(Window, 0, Windows);
            Array.Clear(Help, 0, HelpBytes);
            for (int i = 0; i < Labels; i++) { Array.Clear(Label[i], 0, LabelBytes); LabelLength[i] = 0; }
            Array.Clear(Rows, 0, MaxRows);
            AeonModel = 0; KaizouState = 0; CommandIdCount = 0; OverdriveIdCount = 0;
            for (int i = 0; i < Roster.Length; i++) Roster[i] = 0xff;
            Array.Clear(StatInfo, 0, Stats);
            Array.Clear(CommandIds, 0, MaxCommands);
            Array.Clear(OverdriveIds, 0, MaxOverdrives);
            for (int i = 0; i < MaxRows; i++) RowExt[i] = ExtraMenusRowExt.Empty;
            GearValid = false; GearKind = 0; GearId = 0; GearName = 0; GearCharacter = 0; GearKana = 0;
            GearExt = ExtraMenusRowExt.Empty;
            DialogPresent = false; DialogChoices = false; DialogState = 0; DialogCursor = 0;
            DialogTextLength = 0; DialogYesLength = 0; DialogNoLength = 0;
            Array.Clear(DialogTextBytes, 0, DialogText);
            Array.Clear(DialogYes, 0, DialogLabel);
            Array.Clear(DialogNo, 0, DialogLabel);
        }

        /// <summary>Decodes <paramref name="length"/> bytes; false (state cleared) on a short or foreign record.</summary>
        public bool Parse(byte[] b, int length)
        {
            Clear();
            if (b == null || length < WireBytes || b.Length < WireBytes) return false;
            if (b[0] != (byte)'F' || b[1] != (byte)'X' || b[2] != (byte)'X' || b[3] != (byte)'M') return false;
            var s = b.AsSpan();
            if (BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(4)) != WireVersion) return false;
            if (BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(6)) != WireBytes) return false;
            Update = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(8));
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(12));
            Slot = b[14];
            Focus = b[15];
            Ctrl = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(16));
            MainMask = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(20));
            TutoChoice = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(24));
            TutoCtrl = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(28));
            Aeon = b[32];
            AeonCount = b[33];
            AeonPos = b[34];
            CommandCount = Math.Min(b[35], (byte)3);
            Buffer.BlockCopy(b, 36, CommandKinds, 0, 3);
            GrowMask = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(40));
            AffordMask = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(44));
            for (int i = 0; i < Windows; i++)
            {
                int at = 48 + 12 * i;
                Window[i] = new ExtraMenusWindow
                {
                    Present = b[at] != 0,
                    Answer = unchecked((sbyte)b[at + 1]),
                    Rows = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at + 2)),
                    First = BinaryPrimitives.ReadInt16LittleEndian(s.Slice(at + 4)),
                    Cursor = BinaryPrimitives.ReadInt16LittleEndian(s.Slice(at + 6)),
                    State = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(at + 8)),
                };
            }
            HelpLength = Math.Min(b[96], (byte)HelpBytes);
            RowCount = Math.Min((int)b[97], MaxRows);
            LabelCount = Math.Min(b[98], (byte)Labels);
            RowBase = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(100));
            Buffer.BlockCopy(b, HeaderBytes, Help, 0, HelpLength);
            int labels = HeaderBytes + HelpBytes;
            for (int i = 0; i < Labels; i++)
            {
                int at = labels + i * LabelBytes;
                Buffer.BlockCopy(b, at, Label[i], 0, LabelBytes);
                int n = 0;
                while (n < LabelBytes && Label[i][n] != 0) n++;
                LabelLength[i] = n;
            }
            int rows = labels + Labels * LabelBytes;
            for (int i = 0; i < RowCount; i++)
            {
                int at = rows + i * RowBytes;
                Rows[i] = new ExtraMenusRow
                {
                    Id = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at)),
                    Kind = b[at + 2],
                    Value = b[at + 3],
                    Item = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at + 4)),
                    Need = b[at + 6],
                    Flags = b[at + 7],
                    GearName = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at + 8)),
                    GearCharacter = b[at + 10],
                    GearKana = b[at + 11],
                };
            }
            ParseV2(b);
            return true;
        }

        private static ExtraMenusRowExt ReadRowExt(ReadOnlySpan<byte> s)
        {
            return new ExtraMenusRowExt
            {
                A0 = BinaryPrimitives.ReadUInt16LittleEndian(s),
                A1 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(2)),
                A2 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(4)),
                A3 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(6)),
                Slots = Math.Min(s[8], (byte)4),
                EquippedBy = s[9],
                GearFlags = s[10],
                Owned = s[11],
                OwnerChr = s[12],
                SellPrice = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(16)),
            };
        }

        private static void WriteRowExt(Span<byte> s, in ExtraMenusRowExt r)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(s, r.A0);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(2), r.A1);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(4), r.A2);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(6), r.A3);
            s[8] = r.Slots; s[9] = r.EquippedBy; s[10] = r.GearFlags; s[11] = r.Owned;
            s[12] = r.OwnerChr;
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(16), r.SellPrice);
        }

        private void ParseV2(byte[] b)
        {
            var s = b.AsSpan();
            AeonModel = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(ExtAeon));
            KaizouState = b[ExtAeon + 2];
            CommandIdCount = Math.Min(b[ExtAeon + 3], (byte)MaxCommands);
            OverdriveIdCount = Math.Min(b[ExtAeon + 4], (byte)MaxOverdrives);
            Buffer.BlockCopy(b, ExtAeon + 8, Roster, 0, 16);
            for (int k = 0; k < Stats; k++)
            {
                int at = ExtStats + k * StatBytes;
                StatInfo[k] = new ExtraMenusStat
                {
                    Value = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(at)),
                    Limit = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(at + 4)),
                    Item = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at + 8)),
                    Need = b[at + 10], Rise = b[at + 11], Owned = b[at + 12], Flags = b[at + 13],
                };
            }
            for (int k = 0; k < MaxCommands; k++)
                CommandIds[k] = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(ExtCommands + 2 * k));
            for (int k = 0; k < MaxOverdrives; k++)
                OverdriveIds[k] = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(ExtCommands + 2 * (MaxCommands + k)));
            for (int i = 0; i < MaxRows; i++) RowExt[i] = ReadRowExt(s.Slice(ExtRows + i * RowExtBytes));
            int g = ExtGear;
            GearValid = b[g] != 0; GearKind = b[g + 1];
            GearId = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(g + 2));
            GearName = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(g + 4));
            GearCharacter = b[g + 6]; GearKana = b[g + 7];
            GearExt = ReadRowExt(s.Slice(g + 8));
            int d = ExtDialog;
            DialogPresent = b[d] != 0; DialogChoices = b[d + 1] != 0; DialogState = b[d + 2];
            DialogTextLength = Math.Min((int)b[d + 3], DialogText);
            DialogCursor = BinaryPrimitives.ReadInt16LittleEndian(s.Slice(d + 4));
            DialogYesLength = Math.Min((int)b[d + 6], DialogLabel);
            DialogNoLength = Math.Min((int)b[d + 7], DialogLabel);
            Buffer.BlockCopy(b, d + 8, DialogTextBytes, 0, DialogTextLength);
            Buffer.BlockCopy(b, d + 8 + DialogText, DialogYes, 0, DialogYesLength);
            Buffer.BlockCopy(b, d + 8 + DialogText + DialogLabel, DialogNo, 0, DialogNoLength);
        }

        private void EncodeV2(byte[] b)
        {
            var s = b.AsSpan();
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(ExtAeon), AeonModel);
            b[ExtAeon + 2] = KaizouState;
            b[ExtAeon + 3] = Math.Min(CommandIdCount, (byte)MaxCommands);
            b[ExtAeon + 4] = Math.Min(OverdriveIdCount, (byte)MaxOverdrives);
            Buffer.BlockCopy(Roster, 0, b, ExtAeon + 8, 16);
            for (int k = 0; k < Stats; k++)
            {
                int at = ExtStats + k * StatBytes;
                var st = StatInfo[k];
                BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(at), st.Value);
                BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(at + 4), st.Limit);
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at + 8), st.Item);
                b[at + 10] = st.Need; b[at + 11] = st.Rise; b[at + 12] = st.Owned; b[at + 13] = st.Flags;
            }
            for (int k = 0; k < MaxCommands; k++)
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(ExtCommands + 2 * k), CommandIds[k]);
            for (int k = 0; k < MaxOverdrives; k++)
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(ExtCommands + 2 * (MaxCommands + k)), OverdriveIds[k]);
            for (int i = 0; i < MaxRows; i++) WriteRowExt(s.Slice(ExtRows + i * RowExtBytes), RowExt[i]);
            int g = ExtGear;
            b[g] = (byte)(GearValid ? 1 : 0); b[g + 1] = GearKind;
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(g + 2), GearId);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(g + 4), GearName);
            b[g + 6] = GearCharacter; b[g + 7] = GearKana;
            WriteRowExt(s.Slice(g + 8), GearExt);
            int d = ExtDialog;
            b[d] = (byte)(DialogPresent ? 1 : 0); b[d + 1] = (byte)(DialogChoices ? 1 : 0); b[d + 2] = DialogState;
            int tl = Math.Min(DialogTextLength, DialogText), yl = Math.Min(DialogYesLength, DialogLabel);
            int nl = Math.Min(DialogNoLength, DialogLabel);
            b[d + 3] = (byte)tl;
            BinaryPrimitives.WriteInt16LittleEndian(s.Slice(d + 4), DialogCursor);
            b[d + 6] = (byte)yl; b[d + 7] = (byte)nl;
            Buffer.BlockCopy(DialogTextBytes, 0, b, d + 8, tl);
            Buffer.BlockCopy(DialogYes, 0, b, d + 8 + DialogText, yl);
            Buffer.BlockCopy(DialogNo, 0, b, d + 8 + DialogText + DialogLabel, nl);
        }

        /// <summary>For the checks: sets the dialog's text bytes (and Yes/No labels when <paramref name="yes"/> is set).</summary>
        public void SetDialog(byte[] text, byte[]? yes, byte[]? no, short cursor)
        {
            DialogPresent = true;
            DialogChoices = yes != null;
            DialogState = 2;
            DialogCursor = cursor;
            DialogTextLength = Math.Min(text.Length, DialogText);
            Buffer.BlockCopy(text, 0, DialogTextBytes, 0, DialogTextLength);
            DialogYesLength = yes == null ? 0 : Math.Min(yes.Length, DialogLabel);
            if (yes != null) Buffer.BlockCopy(yes, 0, DialogYes, 0, DialogYesLength);
            DialogNoLength = no == null ? 0 : Math.Min(no.Length, DialogLabel);
            if (no != null) Buffer.BlockCopy(no, 0, DialogNo, 0, DialogNoLength);
        }

        /// <summary>Encodes into the wire record (the checks' fixtures use it).</summary>
        public void Encode(byte[] b)
        {
            if (b == null || b.Length < WireBytes) throw new ArgumentException("buffer too short", nameof(b));
            Array.Clear(b, 0, WireBytes);
            var s = b.AsSpan();
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'X'; b[3] = (byte)'M';
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(4), WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(6), WireBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(8), Update);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(12), Flags);
            b[14] = Slot; b[15] = Focus;
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(16), Ctrl);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(20), MainMask);
            BinaryPrimitives.WriteInt32LittleEndian(s.Slice(24), TutoChoice);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(28), TutoCtrl);
            b[32] = Aeon; b[33] = AeonCount; b[34] = AeonPos; b[35] = CommandCount;
            Buffer.BlockCopy(CommandKinds, 0, b, 36, 3);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(40), GrowMask);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(44), AffordMask);
            for (int i = 0; i < Windows; i++)
            {
                int at = 48 + 12 * i;
                var w = Window[i];
                b[at] = (byte)(w.Present ? 1 : 0);
                b[at + 1] = unchecked((byte)w.Answer);
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at + 2), w.Rows);
                BinaryPrimitives.WriteInt16LittleEndian(s.Slice(at + 4), w.First);
                BinaryPrimitives.WriteInt16LittleEndian(s.Slice(at + 6), w.Cursor);
                BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(at + 8), w.State);
            }
            int help = Math.Min((int)HelpLength, HelpBytes);
            int rowCount = Math.Min(RowCount, MaxRows);
            b[96] = (byte)help; b[97] = (byte)rowCount; b[98] = Math.Min(LabelCount, (byte)Labels);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(100), RowBase);
            Buffer.BlockCopy(Help, 0, b, HeaderBytes, help);
            int labels = HeaderBytes + HelpBytes;
            for (int i = 0; i < Labels; i++)
                Buffer.BlockCopy(Label[i], 0, b, labels + i * LabelBytes, Math.Min(LabelLength[i], LabelBytes - 1));
            int rows = labels + Labels * LabelBytes;
            for (int i = 0; i < rowCount; i++)
            {
                int at = rows + i * RowBytes;
                var r = Rows[i];
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at), r.Id);
                b[at + 2] = r.Kind; b[at + 3] = r.Value;
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at + 4), r.Item);
                b[at + 6] = r.Need; b[at + 7] = r.Flags;
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at + 8), r.GearName);
                b[at + 10] = r.GearCharacter; b[at + 11] = r.GearKana;
            }
            EncodeV2(b);
        }

        /// <summary>For the checks: sets label <paramref name="i"/> to raw game-text bytes.</summary>
        public void SetLabel(int i, byte[] text)
        {
            if ((uint)i >= Labels || text == null) return;
            int n = Math.Min(text.Length, LabelBytes - 1);
            Array.Clear(Label[i], 0, LabelBytes);
            Buffer.BlockCopy(text, 0, Label[i], 0, n);
            LabelLength[i] = n;
            if (LabelCount < i + 1) LabelCount = (byte)(i + 1);
        }

        /// <summary>The game's cursor row in the focused window, -1 for none.</summary>
        public int Cursor
        {
            get
            {
                int w = Focus switch
                {
                    FocusAeonCommands => 0,
                    FocusAeonStatus => 1,
                    FocusAeonGrowth => 2,
                    FocusAeonStats => 3,
                    FocusCustomizeGear => 0,
                    FocusCustomizeList => 2,
                    _ => -1,
                };
                if (Focus == FocusAeonList) return AeonCount > 0 ? AeonPos : -1;
                return w >= 0 && Window[w].Present ? Window[w].Cursor : -1;
            }
        }
    }
}
