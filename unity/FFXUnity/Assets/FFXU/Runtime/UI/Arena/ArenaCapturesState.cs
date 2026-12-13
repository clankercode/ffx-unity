#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.Arena
{
    /// <summary>One entry of FFX's 139-entry Monster Arena list paired with its live save capture count.</summary>
    public readonly struct ArenaMonsterEntry
    {
        public readonly ushort Index;
        public readonly ushort MonsterId;
        public readonly ushort SpeciesId;
        public readonly ushort AreaId;
        public readonly byte Captured;

        public ArenaMonsterEntry(ushort index, ushort monsterId, ushort speciesId, ushort areaId, byte captured)
        {
            Index = index;
            MonsterId = monsterId;
            SpeciesId = speciesId;
            AreaId = areaId;
            Captured = captured;
        }

        public bool IsCapturable => Index < ArenaCapturesState.CapturableLen && AreaId < ArenaCapturesState.AreaOriginal;
    }

    /// <summary>
    /// Decoded read-only snapshot of the save's Monster Arena captures (<c>"FXAC"</c> v1, lane B289; shared with
    /// lane B291 <c>capture-helper</c>). Matches <c>native/include/ffx_unity_arena.h</c>.
    /// </summary>
    public sealed class ArenaCapturesState
    {
        public const ushort WireVersion = 1;
        public const int HeaderBytes = 16;
        public const int EntryBytes = 12;
        public const int MonsterListLen = 139;
        public const int CapturableLen = 104;
        public const int WireBytes = HeaderBytes + MonsterListLen * EntryBytes;
        public const byte DefaultMaxCaptures = 10;

        public const ushort FlagValid = 0x01;
        public const ushort FlagArenaUnlocked = 0x02;
        public const ushort FlagAreaConquest = 0x04;
        public const ushort FlagSpeciesConquest = 0x08;
        public const ushort FlagOriginal = 0x10;

        public const ushort AreaOriginal = 100;
        public const ushort AreaSpeciesConquest = 101;
        public const ushort AreaAreaConquest = 102;
        public const ushort SpeciesNone = 1000;

        public ushort Flags;
        public uint Update;
        public int EntryCount;
        public byte MaxCaptures = DefaultMaxCaptures;
        public byte UnlockQuest;
        public readonly ArenaMonsterEntry[] Entries = new ArenaMonsterEntry[MonsterListLen];

        public bool Valid => (Flags & FlagValid) != 0;
        public bool ArenaUnlocked => (Flags & FlagArenaUnlocked) != 0;
        public bool AreaConquestUnlocked => (Flags & FlagAreaConquest) != 0;
        public bool SpeciesConquestUnlocked => (Flags & FlagSpeciesConquest) != 0;
        public bool OriginalUnlocked => (Flags & FlagOriginal) != 0;

        public void Clear()
        {
            Flags = 0;
            Update = 0;
            EntryCount = 0;
            MaxCaptures = DefaultMaxCaptures;
            UnlockQuest = 0;
            Array.Clear(Entries, 0, Entries.Length);
        }

        public bool Decode(ReadOnlySpan<byte> data)
        {
            if (data.Length < HeaderBytes) return false;
            if (data[0] != (byte)'F' || data[1] != (byte)'X' || data[2] != (byte)'A' || data[3] != (byte)'C') return false;
            if (BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(4, 2)) != WireVersion) return false;

            Flags = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
            Update = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8, 4));
            int count = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(12, 2));
            MaxCaptures = data[14] > 0 ? data[14] : DefaultMaxCaptures;
            UnlockQuest = data[15];

            int expectedLen = HeaderBytes + count * EntryBytes;
            if (count > MonsterListLen || data.Length < expectedLen) return false;
            int fit = count;
            EntryCount = fit;
            for (int i = 0; i < fit; i++)
            {
                int o = HeaderBytes + i * EntryBytes;
                ushort idx = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(o, 2));
                ushort mon = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(o + 2, 2));
                ushort sp = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(o + 4, 2));
                ushort area = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(o + 6, 2));
                byte cap = data[o + 8];
                Entries[i] = new ArenaMonsterEntry(idx, mon, sp, area, cap);
            }
            for (int i = fit; i < MonsterListLen; i++) Entries[i] = default;
            return true;
        }

        public bool TryFindByCaptureIndex(ushort captureIndex, out ArenaMonsterEntry entry)
        {
            if (captureIndex < EntryCount && Entries[captureIndex].Index == captureIndex)
            {
                entry = Entries[captureIndex];
                return true;
            }
            for (int i = 0; i < EntryCount; i++)
            {
                if (Entries[i].Index == captureIndex)
                {
                    entry = Entries[i];
                    return true;
                }
            }
            entry = default;
            return false;
        }

        public bool TryFindByMonsterId(ushort monsterId, out ArenaMonsterEntry entry)
        {
            for (int i = 0; i < EntryCount; i++)
            {
                if (Entries[i].MonsterId == monsterId)
                {
                    entry = Entries[i];
                    return true;
                }
            }
            entry = default;
            return false;
        }

        public (int Met, int Total) AreaProgress(ushort areaId, byte minCount = 1)
        {
            if (areaId == 0) return (0, 0);
            int met = 0, total = 0;
            for (int i = 0; i < EntryCount; i++)
            {
                if (Entries[i].AreaId != areaId) continue;
                total++;
                if (Entries[i].Captured >= minCount) met++;
            }
            return (met, total);
        }

        /// <summary>Area Conquest progress for <paramref name="areaId"/> (at least 1 capture of each fiend).</summary>
        public (int Met, int Total) AreaConquestProgress(ushort areaId) => AreaProgress(areaId, 1);

        public (int Met, int Total) SpeciesProgress(ushort speciesId, byte minCount = 1)
        {
            if (speciesId == 0 || speciesId == SpeciesNone) return (0, 0);
            int met = 0, total = 0;
            for (int i = 0; i < EntryCount; i++)
            {
                if (Entries[i].SpeciesId != speciesId) continue;
                total++;
                if (Entries[i].Captured >= minCount) met++;
            }
            return (met, total);
        }
    }
}
