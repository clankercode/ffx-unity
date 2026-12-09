#nullable enable
using System;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>Lane B189: one aeon of the open Summon list as the game holds it ("FXAE" record).</summary>
    internal sealed class AeonInfo
    {
        internal const int MaxCommands = 32;
        public int Index, Flags, Mode, Gauge, GaugeMax, Hp, MaxHp, Mp, MaxMp, Slot;
        public ushort Model;
        public readonly byte[] Stats = new byte[8];
        public int CommandCount, OverdriveCount;
        public readonly ushort[] Commands = new ushort[MaxCommands];
        public readonly ushort[] Overdrives = new ushort[MaxCommands];
        public bool Joined => (Flags & 1) != 0;
        public bool Ko => (Flags & 2) != 0;
        public bool InBattle => (Flags & 4) != 0;
    }

    /// <summary>
    /// Lane B189 (the owner, 2026-12-10: "when summoning an aeon, we need to show a status preview for them (HP, MP,
    /// overdrive, etc)"): the aeons of the open Summon list from <c>ffxu_battle_aeons</c> ("FXAE",
    /// native/include/ffx_unity_battle.h), each one's HP, MP, Overdrive gauge, eight stats and the two command lists
    /// the game's own aeon status window shows, with that window's captions in the game's text. Parsed into reused
    /// storage; <see cref="Version"/> counts up only when anything but the update number changed, so the card sets its
    /// texts again only then.
    /// </summary>
    internal sealed class AeonPreviewModel
    {
        internal const uint Magic = 0x45415846; // "FXAE"
        internal const int Header = 16, MinRecord = 40, MaxAeons = 10, LabelCount = 10, MaxLabel = 64;
        /// <summary>Label slots: the eight stats (strength, defence, magic, magic defence, agility, luck, evasion, accuracy), then the two lists' captions.</summary>
        internal const int CommandsCaption = 8, OverdrivesCaption = 9;

        public int Count;
        public readonly AeonInfo[] Aeons = new AeonInfo[MaxAeons];
        /// <summary>The labels' game-text bytes (no codes), null when the native side sent none.</summary>
        public readonly byte[]?[] Labels = new byte[]?[LabelCount];
        /// <summary>Counts up when the aeons or labels changed.</summary>
        public int Version { get; private set; }

        private byte[] _last = new byte[512];
        private int _lastLength = -1;

        public AeonPreviewModel()
        {
            for (int i = 0; i < MaxAeons; i++) Aeons[i] = new AeonInfo();
        }

        /// <summary>No summon list open (also with a native library from before the call).</summary>
        public void Clear()
        {
            if (Count == 0 && _lastLength <= 0) return;
            Count = 0;
            _lastLength = 0;
            Array.Clear(Labels, 0, Labels.Length);
            Version++;
        }

        /// <summary>The aeon of battler index <paramref name="index"/>, or null when the list holds none.</summary>
        public AeonInfo? Find(int index)
        {
            for (int i = 0; i < Count; i++) if (Aeons[i].Index == index) return Aeons[i];
            return null;
        }

        /// <summary>Reads <paramref name="length"/> bytes of <paramref name="b"/>; false (cleared) when they aren't a whole "FXAE" view.</summary>
        public bool Parse(byte[] b, int length)
        {
            if (b == null || length < Header || length > b.Length || U32(b, 0) != Magic || U16(b, 4) < 1) { Clear(); return false; }
            int record = U16(b, 6);
            if (record < MinRecord) { Clear(); return false; }
            // the same bytes past the update number: nothing to do
            if (length == _lastLength && Same(b, length)) return true;
            int aeons = b[12], labels = b[13];
            if (aeons > MaxAeons || labels > LabelCount) { Clear(); return false; }
            int at = Header;
            for (int i = 0; i < labels; i++)
            {
                if (at >= length) { Clear(); return false; }
                int n = b[at++];
                if (n > MaxLabel || at + n > length) { Clear(); return false; }
                var have = Labels[i];
                if (have == null || have.Length != n || !Equal(have, b, at, n))
                {
                    have = new byte[n];
                    Array.Copy(b, at, have, 0, n);
                    Labels[i] = have;
                }
                at += n;
            }
            for (int i = labels; i < LabelCount; i++) Labels[i] = null;
            for (int i = 0; i < aeons; i++)
            {
                if (at + record > length) { Clear(); return false; }
                var a = Aeons[i];
                a.Index = b[at]; a.Flags = b[at + 1]; a.Mode = b[at + 2]; a.Gauge = b[at + 3]; a.GaugeMax = b[at + 4];
                int c = b[at + 5], o = b[at + 6];
                if (c > AeonInfo.MaxCommands || o > AeonInfo.MaxCommands) { Clear(); return false; }
                a.Hp = I32(b, at + 8); a.MaxHp = I32(b, at + 12); a.Mp = I32(b, at + 16); a.MaxMp = I32(b, at + 20);
                Array.Copy(b, at + 24, a.Stats, 0, 8);
                a.Slot = (short)U16(b, at + 32);
                a.Model = (ushort)U16(b, at + 34);
                at += record;
                if (at + 2 * (c + o) > length) { Clear(); return false; }
                for (int k = 0; k < c; k++) a.Commands[k] = (ushort)U16(b, at + 2 * k);
                at += 2 * c;
                for (int k = 0; k < o; k++) a.Overdrives[k] = (ushort)U16(b, at + 2 * k);
                at += 2 * o;
                a.CommandCount = c; a.OverdriveCount = o;
            }
            Count = aeons;
            if (_last.Length < length) _last = new byte[Math.Max(length, 2 * _last.Length)];
            Array.Copy(b, _last, length);
            _lastLength = length;
            Version++;
            return true;
        }

        // the update number (bytes 8..11) changes every update; everything else is the content
        private bool Same(byte[] b, int length)
        {
            for (int i = 0; i < length; i++)
            {
                if (i >= 8 && i < 12) continue;
                if (_last[i] != b[i]) return false;
            }
            return true;
        }

        private static bool Equal(byte[] have, byte[] b, int at, int n)
        {
            for (int i = 0; i < n; i++) if (have[i] != b[at + i]) return false;
            return true;
        }

        private static int U16(byte[] b, int o) => b[o] | b[o + 1] << 8;
        private static uint U32(byte[] b, int o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);
        private static int I32(byte[] b, int o) => (int)U32(b, o);

        /// <summary>For the checks and the log: one aeon as its numbers.</summary>
        internal static string Describe(AeonInfo a) =>
            $"aeon {a.Index} hp {a.Hp}/{a.MaxHp} mp {a.Mp}/{a.MaxMp} od {a.Gauge}/{a.GaugeMax} mode {a.Mode} "
            + $"str {a.Stats[0]} def {a.Stats[1]} mag {a.Stats[2]} mdef {a.Stats[3]} agi {a.Stats[4]} "
            + $"luck {a.Stats[5]} eva {a.Stats[6]} acc {a.Stats[7]} cmds {a.CommandCount} ods {a.OverdriveCount} "
            + $"flags {a.Flags} slot {a.Slot} model {a.Model:x4}";
    }
}
