#nullable enable
using System;
using System.Globalization;
using UnityEngine;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>High-level screen mode of the Sphere Grid derived from the board header and open panel.</summary>
    internal enum SphereGridMode
    {
        Closed,
        Browse,
        SelectHoming,
        Homing,
        CommandPanel,
        ChooseMoveTarget,
        Moving,
        ConfirmMove,
        ItemsPanel,
        ItemTarget,
        Activating,
        ChangingNode,
        Warping,
        QuitConfirm,
        OtherPanel,
    }

    /// <summary>Per-character runtime state in the "FXSB" v1 snapshot (16 bytes).</summary>
    internal struct BoardCharacter
    {
        internal ushort Node;
        internal byte SlvAvail;
        internal byte SlvSpent;
        internal float WorldX;
        internal float WorldY;
        internal float Radius;
    }

    /// <summary>One decorative/structural cluster on the Sphere Grid (8 bytes).</summary>
    internal struct BoardCluster
    {
        internal short X;
        internal short Y;
        internal ushort MahoKind;
        internal ushort Pad;
    }

    /// <summary>One node on the Sphere Grid (12 bytes).</summary>
    internal struct BoardNode
    {
        internal short X;
        internal short Y;
        internal ushort Kind;
        internal ushort Cluster;
        internal byte ActMask;
        internal byte Flags;
        internal ushort MoveCost;

        internal bool Valid => Kind != 0xffff && Kind != 0xff;
        internal bool Selectable => (Flags & 0x03) != 0;
        internal bool IsActivatedBy(int chr) => chr >= 0 && chr < SphereGridBoard.MaxCharacters && (ActMask & (1 << chr)) != 0;
        internal bool IsActivatedByOther(int chr) => chr >= 0 && chr < SphereGridBoard.MaxCharacters && (ActMask & ~(1 << chr) & 0x7f) != 0;
        internal int MoveCostSlv => MoveCost == 0xffff ? -1 : (MoveCost + 3) >> 2;
    }

    /// <summary>One link between two nodes on the Sphere Grid (8 bytes).</summary>
    internal struct BoardLink
    {
        internal ushort A;
        internal ushort B;
        internal ushort Anchor;
        internal byte Travelled;
        internal byte Flags;

        internal const byte FlagLockBlocked = 0x02;
        internal const byte FlagPendingMove = 0x08;

        internal bool HasAnchor => Anchor != 0xffff;
        internal bool IsTravelledBy(int chr) => chr >= 0 && chr < SphereGridBoard.MaxCharacters && (Travelled & (1 << chr)) != 0;
    }

    /// <summary>One entry in the game's panel.bin node-kind table (8 bytes).</summary>
    internal struct BoardKind
    {
        internal ushort Bits;
        internal ushort Command;
        internal byte Amount;
        internal byte Glyph;
        internal ushort Pad;

        internal bool IsLock => (Bits & 0x8000) != 0;
        internal bool IsAbility => (Bits & 0x0400) != 0;
        internal bool IsEmpty => Bits == 0 && !IsLock;
        internal bool HasBasicGain => !IsLock && (IsAbility || ((Bits & 0x03ff) != 0 && Amount > 0));

        /// <summary>Lock level 1..4 from the panel glyph/category byte (0x12, 0x11, 0x00, 0x10), or 0.</summary>
        internal int LockLevel
        {
            get
            {
                if (!IsLock) return 0;
                switch (Glyph)
                {
                    case 0x12: return 1;
                    case 0x11: return 2;
                    case 0x00: return 3;
                    case 0x10: return 4;
                    default: return 0;
                }
            }
        }

        /// <summary>Displayed stat increment (HP * 50, MP * 5, other stats * 1).</summary>
        internal int DisplayAmount
        {
            get
            {
                if ((Bits & 0x0100) != 0) return Amount * 50;
                if ((Bits & 0x0200) != 0) return Amount * 5;
                return Amount;
            }
        }

        /// <summary>Compact stat/lock badge (e.g. "+4", "+200", "+40", "Lv.1", "").</summary>
        internal string ShortStatBadge()
        {
            if (IsLock)
            {
                switch (LockLevel)
                {
                    case 1: return "Lv.1";
                    case 2: return "Lv.2";
                    case 3: return "Lv.3";
                    case 4: return "Lv.4";
                    default: return "Lock";
                }
            }
            if (IsAbility || IsEmpty) return "";
            if ((Bits & 0x03ff) == 0 || Amount == 0) return "";
            int amt = DisplayAmount;
            switch (amt)
            {
                case 1: return "+1";
                case 2: return "+2";
                case 3: return "+3";
                case 4: return "+4";
                case 20: return "+20";
                case 40: return "+40";
                case 200: return "+200";
                case 300: return "+300";
                default: return "+" + amt.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Human-readable stat or node-category name.</summary>
        internal string StatName()
        {
            if (IsLock) return "Lock";
            if ((Bits & 0x0001) != 0) return "Strength";
            if ((Bits & 0x0002) != 0) return "Defense";
            if ((Bits & 0x0004) != 0) return "Magic";
            if ((Bits & 0x0008) != 0) return "Magic Def";
            if ((Bits & 0x0010) != 0) return "Agility";
            if ((Bits & 0x0020) != 0) return "Luck";
            if ((Bits & 0x0040) != 0) return "Evasion";
            if ((Bits & 0x0080) != 0) return "Accuracy";
            if ((Bits & 0x0100) != 0) return "HP";
            if ((Bits & 0x0200) != 0) return "MP";
            if ((Bits & 0x0400) != 0) return "Ability";
            return "Empty";
        }

        /// <summary>Concise non-localized effect label (e.g. "Strength +4", "HP +200", "Lv.2 Lock", "Ability").</summary>
        internal string EffectLabel()
        {
            if (IsLock)
            {
                int lvl = LockLevel;
                return lvl > 0 ? "Lv." + lvl.ToString(CultureInfo.InvariantCulture) + " Lock" : "Lock";
            }
            if (IsAbility) return "Ability";
            if ((Bits & 0x03ff) != 0 && Amount > 0)
                return StatName() + " " + ShortStatBadge();
            return "Empty";
        }
    }

    /// <summary>One sphere item entry in the party's sphere inventory snapshot (12 bytes).</summary>
    internal struct BoardSphere
    {
        internal ushort ItemId;
        internal byte SphereId;
        internal byte Count;
        internal ushort Behaviour;
        internal ushort Activates;
        internal byte Range;
        internal byte Special;
        internal ushort Pad;

        /// <summary>Ordinary basic activator (Power, Mana, Speed, Ability, Fortune — never Key/Warp/Clear/Master/Creation).</summary>
        internal bool IsOrdinaryActivator => Special == 0 && Behaviour == 1 && Range != 0x20;
        internal bool IsKeySphere => Special >= 1 && Special <= 4;
        /// <summary>Empty-node stat-creating fill sphere (Luck 5, HP 6, MP 7, Str..Acc 16..22; never Clear 23 or Key 1..4).</summary>
        internal bool IsEmptyNodeFillSphere => (Special >= 5 && Special <= 7) || (Special >= 16 && Special <= 22);
        internal bool IsAnywhere => Range == 0x20;
    }

    /// <summary>
    /// Compact binary min-heap keyed by integer priority (Unity Mono / .NET Standard 2.1 lacks PriorityQueue).
    /// </summary>
    internal sealed class IntMinHeap
    {
        private int[] _items;
        private int[] _priorities;
        private int _count;

        internal IntMinHeap(int initialCapacity = 64)
        {
            int cap = initialCapacity < 8 ? 8 : initialCapacity;
            _items = new int[cap];
            _priorities = new int[cap];
        }

        internal int Count => _count;

        internal void Clear() => _count = 0;

        internal void Enqueue(int item, int priority)
        {
            if (_count == _items.Length)
            {
                int nextCap = _items.Length * 2;
                Array.Resize(ref _items, nextCap);
                Array.Resize(ref _priorities, nextCap);
            }
            int i = _count++;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (_priorities[p] <= priority) break;
                _items[i] = _items[p];
                _priorities[i] = _priorities[p];
                i = p;
            }
            _items[i] = item;
            _priorities[i] = priority;
        }

        internal bool TryDequeue(out int item, out int priority)
        {
            if (_count == 0)
            {
                item = 0;
                priority = 0;
                return false;
            }
            item = _items[0];
            priority = _priorities[0];
            int lastIdx = --_count;
            if (lastIdx > 0)
            {
                int lastItem = _items[lastIdx];
                int lastPrio = _priorities[lastIdx];
                int i = 0;
                int half = _count >> 1;
                while (i < half)
                {
                    int child = (i << 1) + 1;
                    int right = child + 1;
                    if (right < _count && _priorities[right] < _priorities[child])
                        child = right;
                    if (lastPrio <= _priorities[child]) break;
                    _items[i] = _items[child];
                    _priorities[i] = _priorities[child];
                    i = child;
                }
                _items[i] = lastItem;
                _priorities[i] = lastPrio;
            }
            return true;
        }
    }

    /// <summary>
    /// Zero-allocation decoder and cached CSR adjacency representation of the frozen "FXSB" v1 Sphere Grid binary
    /// snapshot (24576 bytes, little-endian).
    /// </summary>
    internal sealed class SphereGridBoard
    {
        internal const int Bytes = 24576;
        internal const ushort FormatVersion = 1;

        internal const int MaxCharacters = 7;
        internal const int MaxClusters = 128;
        internal const int MaxNodes = 1024;
        internal const int MaxLinks = 1024;
        internal const int MaxKinds = 130;
        internal const int MaxSpheres = 32;

        internal const int CharactersAt = 80;
        internal const int CharacterBytes = 16;
        internal const int ClustersAt = 192;
        internal const int ClusterBytes = 8;
        internal const int NodesAt = 1216;
        internal const int NodeBytes = 12;
        internal const int LinksAt = 13504;
        internal const int LinkBytes = 8;
        internal const int KindsAt = 21696;
        internal const int KindBytes = 8;
        internal const int SpheresAt = 22736;
        internal const int SphereBytes = 12;

        // BusyFlags bits (header offset 22).
        internal const byte BusySavedStateActive = 0x01;
        internal const byte BusyFreeStickMoving = 0x02;
        internal const byte BusyItemFrameTween = 0x04;
        internal const byte BusyVfxActive = 0x08;
        internal const byte BusyTargetPulse = 0x10;
        internal const byte BusyMoveConfirmHeader = 0x20;
        internal const byte BusyQuitConfirmHeader = 0x40;

        // CmdPanelLocked bits (header offset 23).
        internal const byte CmdMoveLocked = 0x01;
        internal const byte CmdUseLocked = 0x02;

        // Engine state RVAs (FFX.exe RVA = VA - 0x00400000).
        internal const uint RvaHelp = 0x00645010u;
        internal const uint RvaSelectHoming = 0x0065a020u;
        internal const uint RvaHomeOnNode = 0x00659e80u;
        internal const uint RvaChooseMove = 0x00644ef0u;
        internal const uint RvaMoving = 0x00659990u;
        internal const uint RvaOpenActivate = 0x00648230u;
        internal const uint RvaItemTarget = 0x006452d0u;
        internal const uint RvaRestoreSaved = 0x00648280u;
        internal const uint RvaChangingNode = 0x00647d50u;
        internal const uint RvaWarping = 0x00647f00u;

        // Interactive panel handler RVAs (g_AbmapPad + 0x2704).
        internal const uint HandlerQuit = 0x00656060u;
        internal const uint HandlerActivate = 0x00656160u;
        internal const uint HandlerCommand = 0x00656330u;
        internal const uint HandlerItems = 0x006560d0u;

        private static readonly Color[] s_characterColors = new Color[]
        {
            new Color(0x40 / 255f, 0xb8 / 255f, 0xf0 / 255f, 1f), // 0 Tidus   #40b8f0
            new Color(0xd0 / 255f, 0xc8 / 255f, 0xff / 255f, 1f), // 1 Yuna    #d0c8ff
            new Color(0xee / 255f, 0x55 / 255f, 0x38 / 255f, 1f), // 2 Auron   #ee5538
            new Color(0x54 / 255f, 0x78 / 255f, 0xff / 255f, 1f), // 3 Kimahri #5478ff
            new Color(0xf2 / 255f, 0xb6 / 255f, 0x40 / 255f, 1f), // 4 Wakka   #f2b640
            new Color(0xc8 / 255f, 0x68 / 255f, 0xf0 / 255f, 1f), // 5 Lulu    #c868f0
            new Color(0x48 / 255f, 0xdc / 255f, 0x7c / 255f, 1f), // 6 Rikku   #48dc7c
        };

        private static readonly Color s_fallbackColor = new Color(0.75f, 0.80f, 0.85f, 1f);

        // Header fields.
        internal uint Update;
        internal bool Open;
        internal byte GridKind;
        internal byte TexSet;
        internal byte CurrentChr;
        internal byte JoinedMask;
        internal byte Zoom;
        internal byte Tilt;
        internal byte FadeFrame;
        internal byte BusyFlags;
        internal byte CmdPanelLocked;
        internal uint StateRva;
        internal uint SavedStateRva;
        internal ushort CursorNode;
        internal ushort MoveStart;
        internal ushort MoveTarget;
        internal ushort SelectedSphereItem;
        internal int PendingSlv;
        internal float CamX;
        internal float CamY;
        internal int ClusterCount;
        internal int NodeCount;
        internal int LinkCount;
        internal int KindCount;
        internal int SphereCount;

        // Pre-allocated payload arrays (zero per-frame allocations).
        internal readonly BoardCharacter[] Characters = new BoardCharacter[MaxCharacters];
        internal readonly BoardCluster[] Clusters = new BoardCluster[MaxClusters];
        internal readonly BoardNode[] Nodes = new BoardNode[MaxNodes];
        internal readonly BoardLink[] Links = new BoardLink[MaxLinks];
        internal readonly BoardKind[] Kinds = new BoardKind[MaxKinds];
        internal readonly BoardSphere[] Spheres = new BoardSphere[MaxSpheres];

        // Flat CSR adjacency (rebuilt only when geometry changes).
        internal readonly int[] NodeLinkOffsets = new int[MaxNodes + 1];
        internal readonly int[] NodeLinkIndices = new int[MaxLinks * 2];
        private readonly int[] _degreeScratch = new int[MaxNodes];
        private readonly int[] _writeCursor = new int[MaxNodes];

        private ulong _geometryHash;
        private int _adjNodeCount = -1;
        private int _adjLinkCount = -1;
        private byte _adjGridKind = 0xff;

        internal ulong GeometryVersion { get; private set; }
        internal Vector2 BoundsMin { get; private set; }
        internal Vector2 BoundsMax { get; private set; }

        internal bool Fading => FadeFrame <= 20;
        internal bool Busy => (BusyFlags & (BusySavedStateActive | BusyFreeStickMoving | BusyVfxActive)) != 0;
        internal bool SavedStateActive => (BusyFlags & BusySavedStateActive) != 0;
        internal bool FreeStickMoving => (BusyFlags & BusyFreeStickMoving) != 0;
        internal bool ItemFrameTween => (BusyFlags & BusyItemFrameTween) != 0;
        internal bool VfxActive => (BusyFlags & BusyVfxActive) != 0;
        internal bool TargetPulse => (BusyFlags & BusyTargetPulse) != 0;
        internal bool MoveConfirmHeader => (BusyFlags & BusyMoveConfirmHeader) != 0;
        internal bool QuitConfirmHeader => (BusyFlags & BusyQuitConfirmHeader) != 0;
        internal bool MoveLocked => (CmdPanelLocked & CmdMoveLocked) != 0;
        internal bool UseLocked => (CmdPanelLocked & CmdUseLocked) != 0;

        internal bool IsJoined(int chr) => chr >= 0 && chr < MaxCharacters && (JoinedMask & (1 << chr)) != 0;

        /// <summary>
        /// Writes the character indices (0..<see cref="MaxCharacters"/>-1) that have activated
        /// <paramref name="nodeIdx"/> into <paramref name="dst"/> in ascending character order and returns the count.
        /// Returns 0 for out-of-range, invalid, empty, or lock nodes. Zero allocations.
        /// </summary>
        internal int UnlockedCharactersOf(int nodeIdx, int[] dst)
        {
            if (dst == null || dst.Length == 0 || (uint)nodeIdx >= (uint)NodeCount) return 0;
            var node = Nodes[nodeIdx];
            if (!node.Valid) return 0;
            if (TryGetKind(node.Kind, out var kind) && (kind.IsLock || kind.IsEmpty)) return 0;
            byte mask = node.ActMask;
            if ((mask & 0x7f) == 0) return 0;
            int count = 0;
            for (int c = 0; c < MaxCharacters && count < dst.Length; c++)
            {
                if ((mask & (1 << c)) != 0)
                    dst[count++] = c;
            }
            return count;
        }

        /// <summary>Vibrant per-character signature color for characters 0..6.</summary>
        internal static Color CharacterColor(int chr) =>
            chr >= 0 && chr < s_characterColors.Length ? s_characterColors[chr] : s_fallbackColor;

        /// <summary>
        /// Effective panel.bin kind lookup matching <c>MsGetExcelData</c>: returns false for 0xffff/0xff or empty table,
        /// exact row when <c>kind &lt; KindCount</c>, otherwise falls back to <c>Kinds[0]</c>.
        /// </summary>
        internal bool TryGetKind(ushort kind, out BoardKind info)
        {
            if (kind == 0xffff || kind == 0xff || KindCount <= 0)
            {
                info = default;
                return false;
            }
            if (kind < KindCount)
            {
                info = Kinds[kind];
                return true;
            }
            info = Kinds[0];
            return true;
        }

        /// <summary>Exact panel.bin kind lookup without falling back to <c>Kinds[0]</c>.</summary>
        internal bool TryGetExactKind(ushort kind, out BoardKind info)
        {
            if (kind == 0xffff || kind == 0xff || kind >= KindCount)
            {
                info = default;
                return false;
            }
            info = Kinds[kind];
            return true;
        }

        /// <summary>Finds a sphere entry index by its item id, or returns false.</summary>
        internal bool TryFindSphere(int itemId, out int index)
        {
            for (int i = 0; i < SphereCount; i++)
            {
                if (Spheres[i].ItemId == itemId)
                {
                    index = i;
                    return true;
                }
            }
            index = -1;
            return false;
        }

        /// <summary>Returns the held count of <paramref name="itemId"/> in the sphere snapshot, or 0.</summary>
        internal int SphereHeldCount(int itemId) =>
            TryFindSphere(itemId, out int idx) ? Spheres[idx].Count : 0;

        /// <summary>Classifies the live Sphere Grid mode from <see cref="Open"/>, <paramref name="panel"/>, <see cref="StateRva"/>, and <see cref="SavedStateRva"/>.</summary>
        internal SphereGridMode ClassifyMode(SphereGridPanel? panel)
        {
            if (!Open) return SphereGridMode.Closed;

            // Check active interactive menu panels first.
            if (panel != null && panel.Open && panel.Panel >= 0)
            {
                if (panel.Handler != 0)
                {
                    if (panel.Panel == SphereGridPanel.CommandPanel || panel.Handler == HandlerCommand)
                        return SphereGridMode.CommandPanel;
                    if (panel.Panel == SphereGridPanel.ItemsPanel || panel.Handler == HandlerItems)
                        return SphereGridMode.ItemsPanel;
                    if (panel.Panel == SphereGridPanel.ConfirmPanel)
                    {
                        if (panel.Handler == HandlerQuit) return SphereGridMode.QuitConfirm;
                        if (panel.Handler == HandlerActivate) return SphereGridMode.ConfirmMove;
                        if (QuitConfirmHeader) return SphereGridMode.QuitConfirm;
                        if (MoveConfirmHeader) return SphereGridMode.ConfirmMove;
                        return SphereGridMode.OtherPanel;
                    }
                    if (panel.Handler == HandlerQuit) return SphereGridMode.QuitConfirm;
                    if (panel.Handler == HandlerActivate) return SphereGridMode.ConfirmMove;
                    return SphereGridMode.OtherPanel;
                }

                // Handler == 0: synthetic/fallback check for known interactive panel slots (non-interactive help pages stay Browse).
                if (panel.Panel == SphereGridPanel.CommandPanel) return SphereGridMode.CommandPanel;
                if (panel.Panel == SphereGridPanel.ItemsPanel) return SphereGridMode.ItemsPanel;
                if (panel.Panel == SphereGridPanel.ConfirmPanel)
                {
                    if (QuitConfirmHeader) return SphereGridMode.QuitConfirm;
                    if (MoveConfirmHeader) return SphereGridMode.ConfirmMove;
                    return SphereGridMode.OtherPanel;
                }
            }

            SphereGridMode byState = ClassifyStateRva(StateRva);
            if (byState != SphereGridMode.Closed) return byState;

            if (SavedStateRva != 0 && SavedStateRva != StateRva)
            {
                SphereGridMode bySaved = ClassifyStateRva(SavedStateRva);
                if (bySaved != SphereGridMode.Closed) return bySaved;
            }

            if (QuitConfirmHeader) return SphereGridMode.QuitConfirm;
            if (MoveConfirmHeader) return SphereGridMode.ConfirmMove;
            if (VfxActive) return SphereGridMode.Activating;
            return SphereGridMode.Browse;
        }

        private static SphereGridMode ClassifyStateRva(uint rva)
        {
            switch (rva)
            {
                case RvaHelp: return SphereGridMode.Browse;
                case RvaSelectHoming: return SphereGridMode.SelectHoming;
                case RvaHomeOnNode: return SphereGridMode.Homing;
                case RvaChooseMove: return SphereGridMode.ChooseMoveTarget;
                case RvaMoving: return SphereGridMode.Moving;
                case RvaOpenActivate: return SphereGridMode.ConfirmMove;
                case RvaItemTarget: return SphereGridMode.ItemTarget;
                case RvaRestoreSaved: return SphereGridMode.Activating;
                case RvaChangingNode: return SphereGridMode.ChangingNode;
                case RvaWarping: return SphereGridMode.Warping;
                default: return SphereGridMode.Closed;
            }
        }

        /// <summary>Zero-allocation parse of an "FXSB" v1 binary buffer (24576 bytes, little-endian).</summary>
        internal bool Parse(byte[]? b, int length)
        {
            Open = false;
            if (b == null || length < Bytes || b.Length < Bytes) return false;
            if (b[0] != (byte)'F' || b[1] != (byte)'X' || b[2] != (byte)'S' || b[3] != (byte)'B') return false;
            if (ReadU16(b, 4) != FormatVersion) return false;
            if (ReadU32(b, 6) < (uint)Bytes) return false;

            Update = ReadU32(b, 10);
            Open = b[14] != 0;
            GridKind = b[15];
            TexSet = b[16];
            CurrentChr = b[17];
            JoinedMask = b[18];
            Zoom = b[19];
            Tilt = b[20];
            FadeFrame = b[21];
            BusyFlags = b[22];
            CmdPanelLocked = b[23];
            StateRva = ReadU32(b, 24);
            SavedStateRva = ReadU32(b, 28);
            CursorNode = ReadU16(b, 32);
            MoveStart = ReadU16(b, 34);
            MoveTarget = ReadU16(b, 36);
            SelectedSphereItem = ReadU16(b, 38);
            PendingSlv = ReadI32(b, 40);
            CamX = ReadF32(b, 44);
            CamY = ReadF32(b, 48);

            ClusterCount = Math.Min((int)ReadU16(b, 52), MaxClusters);
            NodeCount = Math.Min((int)ReadU16(b, 54), MaxNodes);
            LinkCount = Math.Min((int)ReadU16(b, 56), MaxLinks);
            KindCount = Math.Min((int)ReadU16(b, 58), MaxKinds);
            SphereCount = Math.Min((int)ReadU16(b, 60), MaxSpheres);

            for (int i = 0; i < MaxCharacters; i++)
            {
                int o = CharactersAt + i * CharacterBytes;
                Characters[i].Node = ReadU16(b, o);
                Characters[i].SlvAvail = b[o + 2];
                Characters[i].SlvSpent = b[o + 3];
                Characters[i].WorldX = ReadF32(b, o + 4);
                Characters[i].WorldY = ReadF32(b, o + 8);
                Characters[i].Radius = ReadF32(b, o + 12);
            }

            for (int i = 0; i < ClusterCount; i++)
            {
                int o = ClustersAt + i * ClusterBytes;
                Clusters[i].X = ReadI16(b, o);
                Clusters[i].Y = ReadI16(b, o + 2);
                Clusters[i].MahoKind = ReadU16(b, o + 4);
                Clusters[i].Pad = ReadU16(b, o + 6);
            }

            for (int i = 0; i < NodeCount; i++)
            {
                int o = NodesAt + i * NodeBytes;
                Nodes[i].X = ReadI16(b, o);
                Nodes[i].Y = ReadI16(b, o + 2);
                Nodes[i].Kind = ReadU16(b, o + 4);
                Nodes[i].Cluster = ReadU16(b, o + 6);
                Nodes[i].ActMask = b[o + 8];
                Nodes[i].Flags = b[o + 9];
                Nodes[i].MoveCost = ReadU16(b, o + 10);
            }

            for (int i = 0; i < LinkCount; i++)
            {
                int o = LinksAt + i * LinkBytes;
                Links[i].A = ReadU16(b, o);
                Links[i].B = ReadU16(b, o + 2);
                Links[i].Anchor = ReadU16(b, o + 4);
                Links[i].Travelled = b[o + 6];
                Links[i].Flags = b[o + 7];
            }

            for (int i = 0; i < KindCount; i++)
            {
                int o = KindsAt + i * KindBytes;
                Kinds[i].Bits = ReadU16(b, o);
                Kinds[i].Command = ReadU16(b, o + 2);
                Kinds[i].Amount = b[o + 4];
                Kinds[i].Glyph = b[o + 5];
                Kinds[i].Pad = ReadU16(b, o + 6);
            }

            for (int i = 0; i < SphereCount; i++)
            {
                int o = SpheresAt + i * SphereBytes;
                Spheres[i].ItemId = ReadU16(b, o);
                Spheres[i].SphereId = b[o + 2];
                Spheres[i].Count = b[o + 3];
                Spheres[i].Behaviour = ReadU16(b, o + 4);
                Spheres[i].Activates = ReadU16(b, o + 6);
                Spheres[i].Range = b[o + 8];
                Spheres[i].Special = b[o + 9];
                Spheres[i].Pad = ReadU16(b, o + 10);
            }

            RebuildAdjacencyIfNeeded();
            return true;
        }

        /// <summary>Encodes this board into an "FXSB" v1 binary buffer (24576 bytes, little-endian) for tests and tools.</summary>
        internal int Encode(byte[] dst)
        {
            if (dst == null || dst.Length < Bytes) return 0;
            Array.Clear(dst, 0, Bytes);

            dst[0] = (byte)'F';
            dst[1] = (byte)'X';
            dst[2] = (byte)'S';
            dst[3] = (byte)'B';
            WriteU16(dst, 4, FormatVersion);
            WriteU32(dst, 6, (uint)Bytes);
            WriteU32(dst, 10, Update);
            dst[14] = Open ? (byte)1 : (byte)0;
            dst[15] = GridKind;
            dst[16] = TexSet;
            dst[17] = CurrentChr;
            dst[18] = JoinedMask;
            dst[19] = Zoom;
            dst[20] = Tilt;
            dst[21] = FadeFrame;
            dst[22] = BusyFlags;
            dst[23] = CmdPanelLocked;
            WriteU32(dst, 24, StateRva);
            WriteU32(dst, 28, SavedStateRva);
            WriteU16(dst, 32, CursorNode);
            WriteU16(dst, 34, MoveStart);
            WriteU16(dst, 36, MoveTarget);
            WriteU16(dst, 38, SelectedSphereItem);
            WriteI32(dst, 40, PendingSlv);
            WriteF32(dst, 44, CamX);
            WriteF32(dst, 48, CamY);

            int clusterCount = Math.Clamp(ClusterCount, 0, MaxClusters);
            int nodeCount = Math.Clamp(NodeCount, 0, MaxNodes);
            int linkCount = Math.Clamp(LinkCount, 0, MaxLinks);
            int kindCount = Math.Clamp(KindCount, 0, MaxKinds);
            int sphereCount = Math.Clamp(SphereCount, 0, MaxSpheres);

            WriteU16(dst, 52, (ushort)clusterCount);
            WriteU16(dst, 54, (ushort)nodeCount);
            WriteU16(dst, 56, (ushort)linkCount);
            WriteU16(dst, 58, (ushort)kindCount);
            WriteU16(dst, 60, (ushort)sphereCount);

            for (int i = 0; i < MaxCharacters; i++)
            {
                int o = CharactersAt + i * CharacterBytes;
                WriteU16(dst, o, Characters[i].Node);
                dst[o + 2] = Characters[i].SlvAvail;
                dst[o + 3] = Characters[i].SlvSpent;
                WriteF32(dst, o + 4, Characters[i].WorldX);
                WriteF32(dst, o + 8, Characters[i].WorldY);
                WriteF32(dst, o + 12, Characters[i].Radius);
            }

            for (int i = 0; i < clusterCount; i++)
            {
                int o = ClustersAt + i * ClusterBytes;
                WriteI16(dst, o, Clusters[i].X);
                WriteI16(dst, o + 2, Clusters[i].Y);
                WriteU16(dst, o + 4, Clusters[i].MahoKind);
                WriteU16(dst, o + 6, Clusters[i].Pad);
            }

            for (int i = 0; i < nodeCount; i++)
            {
                int o = NodesAt + i * NodeBytes;
                WriteI16(dst, o, Nodes[i].X);
                WriteI16(dst, o + 2, Nodes[i].Y);
                WriteU16(dst, o + 4, Nodes[i].Kind);
                WriteU16(dst, o + 6, Nodes[i].Cluster);
                dst[o + 8] = Nodes[i].ActMask;
                dst[o + 9] = Nodes[i].Flags;
                WriteU16(dst, o + 10, Nodes[i].MoveCost);
            }

            for (int i = 0; i < linkCount; i++)
            {
                int o = LinksAt + i * LinkBytes;
                WriteU16(dst, o, Links[i].A);
                WriteU16(dst, o + 2, Links[i].B);
                WriteU16(dst, o + 4, Links[i].Anchor);
                dst[o + 6] = Links[i].Travelled;
                dst[o + 7] = Links[i].Flags;
            }

            for (int i = 0; i < kindCount; i++)
            {
                int o = KindsAt + i * KindBytes;
                WriteU16(dst, o, Kinds[i].Bits);
                WriteU16(dst, o + 2, Kinds[i].Command);
                dst[o + 4] = Kinds[i].Amount;
                dst[o + 5] = Kinds[i].Glyph;
                WriteU16(dst, o + 6, Kinds[i].Pad);
            }

            for (int i = 0; i < sphereCount; i++)
            {
                int o = SpheresAt + i * SphereBytes;
                WriteU16(dst, o, Spheres[i].ItemId);
                dst[o + 2] = Spheres[i].SphereId;
                dst[o + 3] = Spheres[i].Count;
                WriteU16(dst, o + 4, Spheres[i].Behaviour);
                WriteU16(dst, o + 6, Spheres[i].Activates);
                dst[o + 8] = Spheres[i].Range;
                dst[o + 9] = Spheres[i].Special;
                WriteU16(dst, o + 10, Spheres[i].Pad);
            }

            return Bytes;
        }

        internal void Close() => Open = false;

        internal void InvalidateGeometry() => _adjNodeCount = -1;

        /// <summary>
        /// Rebuilds the flat CSR adjacency table (<see cref="NodeLinkOffsets"/> + <see cref="NodeLinkIndices"/>) and
        /// world bounds only when node/link counts, grid kind, or topology/coordinates changed. Preserves ascending
        /// link-index order per node (required for <c>AbmapFindNextConnectingNode</c> tie-breaking). Zero allocations.
        /// </summary>
        internal bool RebuildAdjacencyIfNeeded()
        {
            int n = Math.Clamp(NodeCount, 0, MaxNodes);
            int m = Math.Clamp(LinkCount, 0, MaxLinks);
            ulong h = ComputeGeometryHash(n, m);
            if (n == _adjNodeCount && m == _adjLinkCount && GridKind == _adjGridKind && h == _geometryHash)
                return false;

            _adjNodeCount = n;
            _adjLinkCount = m;
            _adjGridKind = GridKind;
            _geometryHash = h;
            GeometryVersion++;

            for (int i = 0; i < n; i++) _degreeScratch[i] = 0;
            for (int j = 0; j < m; j++)
            {
                int a = Links[j].A;
                int b = Links[j].B;
                if (a == b || a >= n || b >= n) continue;
                _degreeScratch[a]++;
                _degreeScratch[b]++;
            }

            int off = 0;
            for (int i = 0; i < n; i++)
            {
                NodeLinkOffsets[i] = off;
                _writeCursor[i] = off;
                off += _degreeScratch[i];
            }
            NodeLinkOffsets[n] = off;

            for (int j = 0; j < m; j++)
            {
                int a = Links[j].A;
                int b = Links[j].B;
                if (a == b || a >= n || b >= n) continue;
                NodeLinkIndices[_writeCursor[a]++] = j;
                NodeLinkIndices[_writeCursor[b]++] = j;
            }

            bool anyValid = false;
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (Nodes[i].Kind == 0xffff) continue;
                float x = Nodes[i].X;
                float y = Nodes[i].Y;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
                anyValid = true;
            }
            if (anyValid)
            {
                BoundsMin = new Vector2(minX, minY);
                BoundsMax = new Vector2(maxX, maxY);
            }
            else
            {
                BoundsMin = Vector2.zero;
                BoundsMax = Vector2.zero;
            }

            return true;
        }

        internal int NeighborLinkCount(int node)
        {
            if ((uint)node >= (uint)NodeCount) return 0;
            return NodeLinkOffsets[node + 1] - NodeLinkOffsets[node];
        }

        internal int NeighborLinkAt(int node, int index) =>
            NodeLinkIndices[NodeLinkOffsets[node] + index];

        internal int OtherEnd(int linkIdx, int node)
        {
            if ((uint)linkIdx >= (uint)LinkCount) return -1;
            int a = Links[linkIdx].A;
            int b = Links[linkIdx].B;
            if (a == node) return b;
            if (b == node) return a;
            return -1;
        }

        internal bool AreLinked(int a, int b)
        {
            if ((uint)a >= (uint)NodeCount || (uint)b >= (uint)NodeCount) return false;
            int start = NodeLinkOffsets[a];
            int end = NodeLinkOffsets[a + 1];
            for (int k = start; k < end; k++)
            {
                int linkIdx = NodeLinkIndices[k];
                int la = Links[linkIdx].A;
                int lb = Links[linkIdx].B;
                if ((la == a && lb == b) || (lb == a && la == b)) return true;
            }
            return false;
        }

        // ---- Synthetic builder helpers for EditMode unit tests ----

        /// <summary>Resets all counts and header fields so synthetic test boards start from a clean slate.</summary>
        internal void ResetSynthetic(byte gridKind = 0, byte joinedMask = 0x7f)
        {
            Update = 1;
            Open = true;
            GridKind = gridKind;
            TexSet = 0;
            CurrentChr = 0;
            JoinedMask = joinedMask;
            Zoom = 0;
            Tilt = 0;
            FadeFrame = 30;
            BusyFlags = 0;
            CmdPanelLocked = 0;
            StateRva = RvaHelp;
            SavedStateRva = 0;
            CursorNode = 0;
            MoveStart = 0;
            MoveTarget = 0;
            SelectedSphereItem = 0;
            PendingSlv = 0;
            CamX = 0f;
            CamY = 0f;
            ClusterCount = 0;
            NodeCount = 0;
            LinkCount = 0;
            KindCount = 0;
            SphereCount = 0;
            Array.Clear(Characters, 0, Characters.Length);
            InvalidateGeometry();
        }

        internal int AddCluster(short x, short y, ushort mahoKind = 0)
        {
            if (ClusterCount >= MaxClusters) return -1;
            int idx = ClusterCount++;
            Clusters[idx] = new BoardCluster { X = x, Y = y, MahoKind = mahoKind, Pad = 0 };
            return idx;
        }

        internal int AddNode(short x, short y, ushort kind, ushort cluster = 0, byte actMask = 0, byte flags = 0, ushort moveCost = 0xffff)
        {
            if (NodeCount >= MaxNodes) return -1;
            int idx = NodeCount++;
            Nodes[idx] = new BoardNode
            {
                X = x,
                Y = y,
                Kind = kind,
                Cluster = cluster,
                ActMask = actMask,
                Flags = flags,
                MoveCost = moveCost,
            };
            InvalidateGeometry();
            return idx;
        }

        internal int AddLink(ushort a, ushort b, ushort anchor = 0xffff, byte travelled = 0, byte flags = 0)
        {
            if (LinkCount >= MaxLinks) return -1;
            int idx = LinkCount++;
            Links[idx] = new BoardLink
            {
                A = a,
                B = b,
                Anchor = anchor,
                Travelled = travelled,
                Flags = flags,
            };
            InvalidateGeometry();
            return idx;
        }

        internal void SetKind(int index, ushort bits, byte amount = 0, ushort command = 0, byte glyph = 0)
        {
            if (index < 0 || index >= MaxKinds) return;
            Kinds[index] = new BoardKind
            {
                Bits = bits,
                Command = command,
                Amount = amount,
                Glyph = glyph,
                Pad = 0,
            };
            if (index + 1 > KindCount) KindCount = index + 1;
        }

        internal int AddSphere(ushort itemId, byte sphereId, byte count, ushort behaviour, ushort activates, byte range = 1, byte special = 0)
        {
            if (SphereCount >= MaxSpheres) return -1;
            int idx = SphereCount++;
            Spheres[idx] = new BoardSphere
            {
                ItemId = itemId,
                SphereId = sphereId,
                Count = count,
                Behaviour = behaviour,
                Activates = activates,
                Range = range,
                Special = special,
                Pad = 0,
            };
            return idx;
        }

        internal void SetCharacter(int chr, ushort node, byte slvAvail, byte slvSpent = 0)
        {
            if (chr < 0 || chr >= MaxCharacters) return;
            float wx = node < NodeCount ? Nodes[node].X : 0f;
            float wy = node < NodeCount ? Nodes[node].Y : 0f;
            Characters[chr] = new BoardCharacter
            {
                Node = node,
                SlvAvail = slvAvail,
                SlvSpent = slvSpent,
                WorldX = wx,
                WorldY = wy,
                Radius = 0f,
            };
        }

        private ulong ComputeGeometryHash(int n, int m)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, GridKind);
            h = Mix(h, (ulong)ClusterCount);
            h = Mix(h, (ulong)n);
            h = Mix(h, (ulong)m);
            for (int i = 0; i < n; i++)
            {
                ulong packed = ((ulong)(ushort)Nodes[i].X)
                    | (((ulong)(ushort)Nodes[i].Y) << 16)
                    | ((Nodes[i].Kind == 0xffff ? 1UL : 0UL) << 32);
                h = Mix(h, packed);
            }
            for (int j = 0; j < m; j++)
            {
                ulong packed = ((ulong)Links[j].A)
                    | (((ulong)Links[j].B) << 16)
                    | (((ulong)Links[j].Anchor) << 32);
                h = Mix(h, packed);
            }
            return h;
        }

        private static ulong Mix(ulong h, ulong v) => unchecked((h ^ v) * 1099511628211UL);

        private static ushort ReadU16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        private static short ReadI16(byte[] b, int o) => (short)(b[o] | (b[o + 1] << 8));
        private static uint ReadU32(byte[] b, int o) =>
            (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        private static int ReadI32(byte[] b, int o) => (int)ReadU32(b, o);
        private static float ReadF32(byte[] b, int o) => BitConverter.Int32BitsToSingle(ReadI32(b, o));

        private static void WriteU16(byte[] b, int o, ushort v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
        }

        private static void WriteI16(byte[] b, int o, short v) => WriteU16(b, o, (ushort)v);

        private static void WriteU32(byte[] b, int o, uint v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
            b[o + 2] = (byte)(v >> 16);
            b[o + 3] = (byte)(v >> 24);
        }

        private static void WriteI32(byte[] b, int o, int v) => WriteU32(b, o, (uint)v);

        private static void WriteF32(byte[] b, int o, float v) =>
            WriteI32(b, o, BitConverter.SingleToInt32Bits(v));
    }
}
