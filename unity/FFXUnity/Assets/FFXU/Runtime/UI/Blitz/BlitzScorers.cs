// FFXU (lane B384, blitz-top-scorers): decoded competition top-scorers record ("FXBS" v1, 96 bytes).
#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.Blitz
{
    /// <summary>
    /// Decoded read-only snapshot of the active blitzball competition (Spira League or Yevon Cup tournament) and its
    /// top scorers (<c>ffxu_blitz_scorers</c>, <c>native/include/ffx_unity_blitz.h</c>). Decoded in place with zero
    /// heap allocation after construction.
    /// </summary>
    public sealed class BlitzScorers
    {
        public const ushort WireVersion = 1;
        public const int WireBytes = 96;
        public const int MaxRows = 10;

        public const byte CompNone = 0;
        public const byte CompLeague = 1;
        public const byte CompTournament = 2;

        public const byte FlagInMatch = 0x01;
        public const byte FlagInSetup = 0x02;
        public const byte FlagHalfTime = 0x04;
        public const byte FlagLiveGoals = 0x08;

        public const byte RowOurs = 0x01;
        public const byte AurochsTeam = 5;
        public const byte FreeAgentTeam = 0xff;

        public struct Row
        {
            public byte Player;
            public byte Team;
            public byte Rank;
            public byte Flags;
            public ushort Goals;
            public ushort MatchGoals;

            public bool Ours => (Flags & RowOurs) != 0;
        }

        public uint Update;
        public byte Competition;
        public byte Round;
        public byte Flags;
        public byte Count;
        public readonly Row[] Rows = new Row[MaxRows];

        /// <summary>
        /// Content signature (FNV-1a over competition, round, flags, count, and rows, excluding <see cref="Update"/>).
        /// Changes only when the competition state or a scorer row changes, letting listeners skip work on idle frames.
        /// </summary>
        public ulong ContentSignature { get; private set; }

        /// <summary>Monotonically increments whenever <see cref="ContentSignature"/> changes.</summary>
        public int Version { get; private set; }

        /// <summary>Forces listeners (such as Lua mods caching localized names) to refresh on the next poll.</summary>
        public void BumpVersion() => Version++;

        public bool Active => Competition == CompLeague || Competition == CompTournament;
        public bool InMatch => (Flags & FlagInMatch) != 0;
        public bool InSetup => (Flags & FlagInSetup) != 0;
        public bool HalfTime => (Flags & FlagHalfTime) != 0;
        public bool LiveGoalsIncluded => (Flags & FlagLiveGoals) != 0;

        public string CompetitionName => Competition switch
        {
            CompLeague => "league",
            CompTournament => "tournament",
            _ => "",
        };

        public BlitzScorers() { Clear(); }

        public void Clear()
        {
            Update = 0;
            Competition = CompNone;
            Round = 0;
            Flags = 0;
            Count = 0;
            Array.Clear(Rows, 0, MaxRows);
            RecomputeSignature();
        }

        /// <summary>
        /// Decodes <paramref name="buffer"/>'s first <paramref name="length"/> bytes; returns false (and clears) if
        /// the buffer is not a valid <c>"FXBS"</c> v1 record or has <see cref="CompNone"/>.
        /// </summary>
        public bool Decode(byte[] buffer, int length)
        {
            if (buffer == null || length < WireBytes || buffer.Length < WireBytes
                || buffer[0] != (byte)'F' || buffer[1] != (byte)'X' || buffer[2] != (byte)'B' || buffer[3] != (byte)'S')
            {
                Clear();
                return false;
            }
            var span = buffer.AsSpan(0, WireBytes);
            ushort ver = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2));
            ushort bytes = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2));
            if (ver != WireVersion || bytes != WireBytes)
            {
                Clear();
                return false;
            }
            byte comp = span[12];
            if (comp != CompLeague && comp != CompTournament)
            {
                Clear();
                return false;
            }

            Update = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
            Competition = comp;
            Round = span[13];
            Flags = span[14];
            byte cnt = span[15];
            Count = cnt > MaxRows ? (byte)MaxRows : cnt;
            for (int i = 0; i < MaxRows; i++)
            {
                if (i < Count)
                {
                    int at = 16 + i * 8;
                    Rows[i] = new Row
                    {
                        Player = span[at],
                        Team = span[at + 1],
                        Rank = span[at + 2],
                        Flags = span[at + 3],
                        Goals = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(at + 4, 2)),
                        MatchGoals = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(at + 6, 2)),
                    };
                }
                else
                {
                    Rows[i] = default;
                }
            }
            RecomputeSignature();
            return true;
        }

        /// <summary>Recomputes <see cref="ContentSignature"/> and bumps <see cref="Version"/> on change (for tests too).</summary>
        public void RecomputeSignature()
        {
            ulong h = 14695981039346656037UL;
            Mix(ref h, Competition);
            Mix(ref h, Round);
            Mix(ref h, Flags);
            Mix(ref h, Count);
            for (int i = 0; i < Count && i < MaxRows; i++)
            {
                var r = Rows[i];
                Mix(ref h, r.Player);
                Mix(ref h, r.Team);
                Mix(ref h, r.Rank);
                Mix(ref h, r.Flags);
                Mix(ref h, r.Goals);
                Mix(ref h, r.MatchGoals);
            }
            if (h != ContentSignature)
            {
                ContentSignature = h;
                Version++;
            }
        }

        private static void Mix(ref ulong h, ulong v)
        {
            h ^= v;
            h *= 1099511628211UL;
        }
    }
}
