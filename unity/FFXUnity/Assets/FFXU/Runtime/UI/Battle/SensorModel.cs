#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B48: the native Sensor and Scan (Libra) state ("FXSN", native/include/ffx_unity_battle.h) parsed into
    /// reused storage. Hidden values stay zeroed when neither Sensor nor Scan reveals them.
    /// </summary>
    public sealed class SensorState
    {
        public const uint Magic = 0x4e535846; // "FXSN"
        public const int SupportedVersion = 1;
        /// <summary>
        /// The header's length: 61 since lane B319 added its last two words and flags byte (52 before). A buffer
        /// with a shorter header is refused whole, as one with another version is.
        /// </summary>
        public const int HeaderBytes = 61;
        public const int NoActor = 0xff;

        public const byte FlagInBattle = 1 << 0;
        public const byte FlagPartySensor = 1 << 1;
        public const byte FlagShowInfo = 1 << 2;
        public const byte FlagShowHelp = 1 << 3;
        public const byte FlagTargetScanned = 1 << 4;
        public const byte FlagTargetHidden = 1 << 5;
        public const byte FlagScanOpen = 1 << 6;
        public const byte FlagHelpEnabled = 1 << 7;

        /// <summary>Lane B319: bit of the second flags byte (offset 60): the battle has no overkills.</summary>
        public const byte FlagNoOverkill = 1 << 0;

        public const byte ElemFire = 1 << 0;
        public const byte ElemIce = 1 << 1;
        public const byte ElemLightning = 1 << 2;
        public const byte ElemWater = 1 << 3;

        public uint Update;
        public byte Flags;
        public bool InBattle => (Flags & FlagInBattle) != 0;
        public bool PartySensor => (Flags & FlagPartySensor) != 0;
        public bool ShowInfo => (Flags & FlagShowInfo) != 0;
        public bool ShowHelp => (Flags & FlagShowHelp) != 0;
        public bool TargetScanned => (Flags & FlagTargetScanned) != 0;
        public bool TargetHidden => (Flags & FlagTargetHidden) != 0;
        public bool ScanOpen => (Flags & FlagScanOpen) != 0;
        public bool HelpEnabled => (Flags & FlagHelpEnabled) != 0;

        public int TargetActor = NoActor;
        public int TargetHp, TargetMaxHp;
        /// <summary>
        /// Lane B319: the aimed fiend's overkill threshold (the HP damage the action that kills it must deal in
        /// all), read where the HP is (<see cref="ShowInfo"/>); 0 when hidden, when the battle has no overkills
        /// (<see cref="NoOverkill"/>) or when the threshold is not positive: then there is no line.
        /// </summary>
        public int TargetOverkill;
        public byte TargetWeak, TargetAbsorb, TargetImmune, TargetHalf;
        public byte[] TargetHelp = Array.Empty<byte>();
        public readonly List<byte[]> TargetStatuses = new List<byte[]>();

        public int ScanActor = NoActor;
        public short ScanState;
        public int ScanHp, ScanMaxHp;
        public byte ScanStr, ScanMag;
        /// <summary>Lane B319: the scanned monster's overkill threshold, as <see cref="TargetOverkill"/>.</summary>
        public int ScanOverkill;
        public byte ScanWeak, ScanAbsorb, ScanImmune, ScanHalf;
        public byte[] ScanName = Array.Empty<byte>();
        public byte[] ScanHelp = Array.Empty<byte>();
        public readonly List<byte[]> ScanImmunities = new List<byte[]>();

        /// <summary>Lane B319: the battle has no overkills (the game's <c>NO_OVERKILL</c>): both thresholds are 0.</summary>
        public bool NoOverkill;

        public bool TargetHasElements => (TargetWeak | TargetAbsorb | TargetImmune | TargetHalf) != 0;

        public void Clear()
        {
            Update = 0;
            Flags = 0;
            TargetActor = NoActor;
            TargetHp = TargetMaxHp = 0;
            TargetOverkill = 0;
            TargetWeak = TargetAbsorb = TargetImmune = TargetHalf = 0;
            TargetHelp = Array.Empty<byte>();
            TargetStatuses.Clear();
            ScanActor = NoActor;
            ScanState = 0;
            ScanHp = ScanMaxHp = 0;
            ScanStr = ScanMag = 0;
            ScanOverkill = 0;
            ScanWeak = ScanAbsorb = ScanImmune = ScanHalf = 0;
            ScanName = Array.Empty<byte>();
            ScanHelp = Array.Empty<byte>();
            ScanImmunities.Clear();
            NoOverkill = false;
        }

        private static ushort U16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        private static short I16(byte[] b, int o) => (short)U16(b, o);
        private static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        private static int I32(byte[] b, int o) => (int)U32(b, o);

        private static byte[] CopyIfChanged(byte[] existing, byte[] src, int offset, int len)
        {
            if (len <= 0) return Array.Empty<byte>();
            if (existing.Length == len)
            {
                bool same = true;
                for (int i = 0; i < len; i++)
                {
                    if (existing[i] != src[offset + i]) { same = false; break; }
                }
                if (same) return existing;
            }
            var copy = new byte[len];
            Buffer.BlockCopy(src, offset, copy, 0, len);
            return copy;
        }

        private static bool ReadStrings(byte[] b, int length, ref int at, int count, List<byte[]> dst)
        {
            if (count == 0)
            {
                dst.Clear();
                return true;
            }
            // Reuse existing byte[] entries when unchanged so steady frames allocate nothing.
            if (dst.Count > count) dst.RemoveRange(count, dst.Count - count);
            for (int i = 0; i < count; i++)
            {
                if (at >= length) return false;
                int n = b[at++];
                if (at + n > length) return false;
                if (i < dst.Count) dst[i] = CopyIfChanged(dst[i], b, at, n);
                else dst.Add(CopyIfChanged(Array.Empty<byte>(), b, at, n));
                at += n;
            }
            return true;
        }

        /// <summary>Parses <paramref name="length"/> bytes of an "FXSN" buffer; false (and cleared) if invalid.</summary>
        public bool Parse(byte[] b, int length)
        {
            if (b == null || length < HeaderBytes || length > b.Length || U32(b, 0) != Magic)
            {
                Clear();
                return false;
            }
            int version = U16(b, 4);
            int header = U16(b, 6);
            if (version != SupportedVersion || header < HeaderBytes || length < header)
            {
                Clear();
                return false;
            }
            int targetHelpLen = U16(b, 18);
            int targetStatusCount = b[28];
            int scanNameLen = b[46];
            int scanImmunityCount = b[47];
            int scanHelpLen = U16(b, 48);

            int at = header;
            if (at + targetHelpLen > length) { Clear(); return false; }
            var targetHelp = CopyIfChanged(TargetHelp, b, at, targetHelpLen);
            at += targetHelpLen;

            if (!ReadStrings(b, length, ref at, targetStatusCount, TargetStatuses)) { Clear(); return false; }

            if (at + scanNameLen > length) { Clear(); return false; }
            var scanName = CopyIfChanged(ScanName, b, at, scanNameLen);
            at += scanNameLen;

            if (at + scanHelpLen > length) { Clear(); return false; }
            var scanHelp = CopyIfChanged(ScanHelp, b, at, scanHelpLen);
            at += scanHelpLen;

            if (!ReadStrings(b, length, ref at, scanImmunityCount, ScanImmunities)) { Clear(); return false; }

            Update = U32(b, 8);
            Flags = b[12];
            TargetActor = b[13];
            TargetWeak = b[14];
            TargetAbsorb = b[15];
            TargetImmune = b[16];
            TargetHalf = b[17];
            TargetHp = I32(b, 20);
            TargetMaxHp = I32(b, 24);
            TargetOverkill = I32(b, 52);
            TargetHelp = targetHelp;

            ScanActor = b[29];
            ScanState = I16(b, 30);
            ScanHp = I32(b, 32);
            ScanMaxHp = I32(b, 36);
            ScanStr = b[40];
            ScanMag = b[41];
            ScanOverkill = I32(b, 56);
            ScanWeak = b[42];
            ScanAbsorb = b[43];
            ScanImmune = b[44];
            ScanHalf = b[45];
            ScanName = scanName;
            ScanHelp = scanHelp;
            NoOverkill = (b[60] & FlagNoOverkill) != 0;
            return true;
        }
    }

    /// <summary>Pure formatting and visibility helpers for Sensor and Scan (unit-tested in EditMode).</summary>
    public static class SensorModel
    {
        public static readonly (byte Bit, string Label, string Css)[] Elements =
        {
            (SensorState.ElemFire, "Fire", "sensor-elem-fire"),
            (SensorState.ElemIce, "Ice", "sensor-elem-ice"),
            (SensorState.ElemLightning, "Lightning", "sensor-elem-lightning"),
            (SensorState.ElemWater, "Water", "sensor-elem-water"),
        };

        /// <summary>
        /// Lane B319: the overkill line's label, as the box's other labels are (a constant here, next to the
        /// element labels); Scan shows it in capitals.
        /// </summary>
        public const string OverkillLabel = "Overkill";

        /// <summary>
        /// A number as the battle text prints it: invariant digits without separators (the HP line, damage). The
        /// one place to give the HP and overkill numbers another format.
        /// </summary>
        public static string FormatNumber(int n) => n.ToString(CultureInfo.InvariantCulture);

        /// <summary>Formats HP as FFX's info/Scan windows show it ("HP cur / max").</summary>
        public static string FormatHp(int hp, int maxHp) =>
            "HP " + FormatNumber(hp) + " / " + FormatNumber(maxHp);

        /// <summary>
        /// Lane B319: the overkill line ("Overkill 1234") for a threshold; "" when there is none to show (the
        /// battle has no overkills, or the threshold is 0 or less).
        /// </summary>
        public static string FormatOverkill(int threshold) =>
            threshold > 0 ? OverkillLabel + " " + FormatNumber(threshold) : "";

        /// <summary>
        /// The HP text shown next to <paramref name="actorIndex"/> in the target list: populated only for the
        /// currently aimed fiend when Sensor or Scan reveals its info; empty otherwise.
        /// </summary>
        public static string TargetHpText(SensorState st, int actorIndex)
        {
            if (st == null || !st.ShowInfo || st.TargetActor != actorIndex || st.TargetMaxHp <= 0)
                return "";
            // the row asks each update while aiming: build the text only when the numbers change
            if (st.TargetHp != _hpShown || st.TargetMaxHp != _maxShown || _hpText == null)
            {
                _hpShown = st.TargetHp;
                _maxShown = st.TargetMaxHp;
                _hpText = FormatHp(_hpShown, _maxShown);
            }
            return _hpText;
        }

        private static int _hpShown, _maxShown;
        private static string? _hpText;

        /// <summary>Formats an element bitmask as a comma-separated list (e.g. "Fire, Ice"), or "" if none.</summary>
        public static string FormatElements(byte mask)
        {
            if ((mask & 0x0f) == 0) return "";
            string result = "";
            for (int i = 0; i < Elements.Length; i++)
            {
                if ((mask & Elements[i].Bit) == 0) continue;
                result = result.Length == 0 ? Elements[i].Label : result + ", " + Elements[i].Label;
            }
            return result;
        }

        /// <summary>
        /// Builds the compact elemental summary line for the aiming Sensor box (e.g. "Weak: Fire · Absorb: Water"),
        /// or "" when the fiend has no special affinities.
        /// </summary>
        public static string FormatAffinitySummary(byte weak, byte absorb, byte immune, byte half)
        {
            string s = "";
            AppendAffinity(ref s, "Weak", weak);
            AppendAffinity(ref s, "Absorb", absorb);
            AppendAffinity(ref s, "Immune", immune);
            AppendAffinity(ref s, "Half", half);
            return s;
        }

        private static void AppendAffinity(ref string s, string tag, byte mask)
        {
            string elems = FormatElements(mask);
            if (elems.Length == 0) return;
            string part = tag + ": " + elems;
            s = s.Length == 0 ? part : s + "  ·  " + part;
        }
    }
}
