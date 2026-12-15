#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>Display group for non-basic sphere stock chips in the Sphere Grid top bar.</summary>
    internal enum SphereStockGroup : byte
    {
        Special = 0,
        Key = 1,
        Attribute = 2,
        Movement = 3,
        Other = 4,
    }

    /// <summary>Classification of a <see cref="BoardSphere"/> from game item/sphere table data.</summary>
    internal readonly struct SphereStockInfo
    {
        internal readonly bool IncludeInExtraRow;
        internal readonly SphereStockGroup Group;
        internal readonly byte GroupOrder;
        internal readonly Color Color;

        internal SphereStockInfo(bool includeInExtraRow, SphereStockGroup group, byte groupOrder, Color color)
        {
            IncludeInExtraRow = includeInExtraRow;
            Group = group;
            GroupOrder = groupOrder;
            Color = color;
        }
    }

    /// <summary>One held non-basic sphere entry prepared for the Sphere Grid top bar's extra stock row.</summary>
    internal struct SphereStockEntry
    {
        internal BoardSphere Sphere;
        internal SphereStockGroup Group;
        internal byte GroupOrder;
        internal Color Color;
    }

    /// <summary>
    /// Data-driven catalog, grouping, board-matched colouring, and runtime text abbreviation for all non-basic
    /// sphere items discovered from the game's <c>item.bin</c> / <c>sphere.bin</c> tables via
    /// <see cref="SphereGridBoard.Spheres"/>. Zero per-frame allocations and zero hardcoded game strings.
    /// </summary>
    internal static class SphereGridStock
    {
        // Board-harmonious accent colours for sphere types without a dedicated panel.bin node glyph.
        private static readonly Color s_attrActivatorColor = new Color(0.96f, 0.78f, 0.44f, 1f);
        private static readonly Color s_masterColor = new Color(1.00f, 0.90f, 0.42f, 1f);
        private static readonly Color s_specialFallbackColor = new Color(0.94f, 0.84f, 0.56f, 1f);
        private static readonly Color s_clearColor = Color.Lerp(SphereGridIconAtlas.GlyphColor(0x01), Color.white, 0.34f);
        private static readonly Color s_returnColor = new Color(0.42f, 0.86f, 0.96f, 1f);
        private static readonly Color s_friendColor = new Color(0.45f, 0.94f, 0.72f, 1f);
        private static readonly Color s_teleportColor = new Color(0.56f, 0.72f, 1.00f, 1f);
        private static readonly Color s_warpColor = new Color(0.92f, 0.50f, 0.98f, 1f);
        private static readonly Color s_otherColor = new Color(0.72f, 0.84f, 0.88f, 1f);

        /// <summary>
        /// Classifies a <see cref="BoardSphere"/> purely by its <c>sphere.bin</c> record fields
        /// (<see cref="BoardSphere.Behaviour"/>, <see cref="BoardSphere.Range"/>, <see cref="BoardSphere.Special"/>).
        /// Ordinary basic activators (already shown in the primary 5-chip row) are excluded from the extra row;
        /// every other sphere item in <c>sphere.bin</c> is assigned a stable group, order, and board-matched colour.
        /// </summary>
        internal static SphereStockInfo Classify(in BoardSphere sp)
        {
            if (sp.ItemId == 0 || sp.IsOrdinaryActivator)
                return new SphereStockInfo(false, SphereStockGroup.Other, 0, s_otherColor);

            // Group 0: Special / remote activators (Behaviour == 1, non-ordinary).
            if (sp.Behaviour == 1)
            {
                switch (sp.Special)
                {
                    case 8:  return new SphereStockInfo(true, SphereStockGroup.Special, 0, SphereGridIconAtlas.GlyphColor(0x0f)); // Special
                    case 9:  return new SphereStockInfo(true, SphereStockGroup.Special, 1, SphereGridIconAtlas.GlyphColor(0x0e)); // Skill
                    case 10: return new SphereStockInfo(true, SphereStockGroup.Special, 2, SphereGridIconAtlas.GlyphColor(0x0c)); // White Magic
                    case 11: return new SphereStockInfo(true, SphereStockGroup.Special, 3, SphereGridIconAtlas.GlyphColor(0x0d)); // Black Magic
                    case 24: return new SphereStockInfo(true, SphereStockGroup.Special, 4, s_attrActivatorColor);                 // Attribute
                    case 0:  return new SphereStockInfo(true, SphereStockGroup.Special, 5, s_masterColor);                        // Master
                    default: return new SphereStockInfo(true, SphereStockGroup.Special, (byte)(10 + Math.Min((int)sp.Special, 240)), s_specialFallbackColor);
                }
            }

            if (sp.Behaviour == 2)
            {
                // Group 1: Key spheres (Special 1..4 -> Lv.1..Lv.4 Lock colours from panel.bin glyphs).
                switch (sp.Special)
                {
                    case 1: return new SphereStockInfo(true, SphereStockGroup.Key, 0, SphereGridIconAtlas.GlyphColor(0x12)); // Lv.1 Lock
                    case 2: return new SphereStockInfo(true, SphereStockGroup.Key, 1, SphereGridIconAtlas.GlyphColor(0x11)); // Lv.2 Lock
                    case 3: return new SphereStockInfo(true, SphereStockGroup.Key, 2, SphereGridIconAtlas.GlyphColor(0x00)); // Lv.3 Lock
                    case 4: return new SphereStockInfo(true, SphereStockGroup.Key, 3, SphereGridIconAtlas.GlyphColor(0x10)); // Lv.4 Lock
                }

                // Group 2: Attribute / node-creating spheres + Clear sphere (exact board node glyph colours).
                switch (sp.Special)
                {
                    case 6:  return new SphereStockInfo(true, SphereStockGroup.Attribute, 0,  SphereGridIconAtlas.GlyphColor(0x0a)); // HP
                    case 7:  return new SphereStockInfo(true, SphereStockGroup.Attribute, 1,  SphereGridIconAtlas.GlyphColor(0x0b)); // MP
                    case 16: return new SphereStockInfo(true, SphereStockGroup.Attribute, 2,  SphereGridIconAtlas.GlyphColor(0x02)); // Strength
                    case 17: return new SphereStockInfo(true, SphereStockGroup.Attribute, 3,  SphereGridIconAtlas.GlyphColor(0x04)); // Defense
                    case 18: return new SphereStockInfo(true, SphereStockGroup.Attribute, 4,  SphereGridIconAtlas.GlyphColor(0x03)); // Magic
                    case 19: return new SphereStockInfo(true, SphereStockGroup.Attribute, 5,  SphereGridIconAtlas.GlyphColor(0x05)); // Magic Def
                    case 20: return new SphereStockInfo(true, SphereStockGroup.Attribute, 6,  SphereGridIconAtlas.GlyphColor(0x09)); // Agility
                    case 21: return new SphereStockInfo(true, SphereStockGroup.Attribute, 7,  SphereGridIconAtlas.GlyphColor(0x07)); // Evasion
                    case 22: return new SphereStockInfo(true, SphereStockGroup.Attribute, 8,  SphereGridIconAtlas.GlyphColor(0x06)); // Accuracy
                    case 5:  return new SphereStockInfo(true, SphereStockGroup.Attribute, 9,  SphereGridIconAtlas.GlyphColor(0x08)); // Luck
                    case 23: return new SphereStockInfo(true, SphereStockGroup.Attribute, 10, s_clearColor);                         // Clear
                }

                // Group 3: Movement / warp spheres (Special 12 Return, 14 Friend, 13 Teleport, 15 Warp).
                switch (sp.Special)
                {
                    case 12: return new SphereStockInfo(true, SphereStockGroup.Movement, 0, s_returnColor);
                    case 14: return new SphereStockInfo(true, SphereStockGroup.Movement, 1, s_friendColor);
                    case 13: return new SphereStockInfo(true, SphereStockGroup.Movement, 2, s_teleportColor);
                    case 15: return new SphereStockInfo(true, SphereStockGroup.Movement, 3, s_warpColor);
                }
            }

            // Group 4: Any other sphere item discovered from item.bin / sphere.bin.
            return new SphereStockInfo(true, SphereStockGroup.Other, sp.Special, s_otherColor);
        }

        /// <summary>
        /// Maps an empty-node fill sphere's <c>sphere.bin</c> <see cref="BoardSphere.Special"/> code (5..7, 16..22)
        /// to its deterministic HUD display order and matching board node glyph colour.
        /// </summary>
        internal static bool TryGetEmptyFillVisual(byte special, out byte order, out Color color)
        {
            switch (special)
            {
                case 6:  order = 0; color = SphereGridIconAtlas.GlyphColor(0x0a); return true; // HP
                case 7:  order = 1; color = SphereGridIconAtlas.GlyphColor(0x0b); return true; // MP
                case 16: order = 2; color = SphereGridIconAtlas.GlyphColor(0x02); return true; // Strength
                case 17: order = 3; color = SphereGridIconAtlas.GlyphColor(0x04); return true; // Defense
                case 18: order = 4; color = SphereGridIconAtlas.GlyphColor(0x03); return true; // Magic
                case 19: order = 5; color = SphereGridIconAtlas.GlyphColor(0x05); return true; // Magic Def
                case 20: order = 6; color = SphereGridIconAtlas.GlyphColor(0x09); return true; // Agility
                case 21: order = 7; color = SphereGridIconAtlas.GlyphColor(0x07); return true; // Evasion
                case 22: order = 8; color = SphereGridIconAtlas.GlyphColor(0x06); return true; // Accuracy
                case 5:  order = 9; color = SphereGridIconAtlas.GlyphColor(0x08); return true; // Luck
                default: order = 255; color = s_otherColor; return false;
            }
        }

        /// <summary>
        /// Collects all held (<c>Count &gt; 0</c>) non-basic spheres from <paramref name="board"/> into
        /// <paramref name="dst"/> and sorts them stably by (Group, GroupOrder, ItemId). Zero allocations.
        /// </summary>
        internal static int CollectHeldExtras(SphereGridBoard board, SphereStockEntry[] dst)
        {
            if (board == null || dst == null || dst.Length == 0) return 0;
            int count = 0;
            int n = Math.Min(board.SphereCount, SphereGridBoard.MaxSpheres);
            for (int i = 0; i < n && count < dst.Length; i++)
            {
                BoardSphere sp = board.Spheres[i];
                if (sp.Count == 0) continue;
                SphereStockInfo info = Classify(in sp);
                if (!info.IncludeInExtraRow) continue;
                dst[count++] = new SphereStockEntry
                {
                    Sphere = sp,
                    Group = info.Group,
                    GroupOrder = info.GroupOrder,
                    Color = info.Color,
                };
            }

            // In-place insertion sort (<= 32 entries, zero allocation, deterministic order).
            for (int i = 1; i < count; i++)
            {
                SphereStockEntry cur = dst[i];
                int j = i - 1;
                while (j >= 0 && Compare(in dst[j], in cur) > 0)
                {
                    dst[j + 1] = dst[j];
                    j--;
                }
                dst[j + 1] = cur;
            }
            return count;
        }

        private static int Compare(in SphereStockEntry a, in SphereStockEntry b)
        {
            int g = ((int)a.Group).CompareTo((int)b.Group);
            if (g != 0) return g;
            int o = ((int)a.GroupOrder).CompareTo((int)b.GroupOrder);
            if (o != 0) return o;
            return a.Sphere.ItemId.CompareTo(b.Sphere.ItemId);
        }

        /// <summary>
        /// Safely reads a kernel item name from <paramref name="text"/>, tolerating test-only
        /// <see cref="UiText"/> instances whose <see cref="UiText.Game"/> is null.
        /// </summary>
        internal static string SafeKernelName(UiText? text, int itemId)
        {
            if (text == null || itemId <= 0) return "";
            if (text.Game != null) return text.Kernel(itemId, hex: false);
            try
            {
                return text.Kernel(itemId, hex: false);
            }
            catch (NullReferenceException)
            {
                return "";
            }
        }

        /// <summary>
        /// Discovers the shared sphere word prefix or suffix across the game's runtime sphere item names
        /// (e.g. English <c>" Sphere"</c>, Japanese <c>"スフィア"</c>, French <c>"Sphère "</c>, German
        /// <c>"-Sphäroid"</c>) without hardcoding any game strings. Intersects all ordinary activators
        /// (falling back to all board spheres if fewer than two ordinary activators have names) so accidental
        /// extra characters shared by only two names are never mistaken for the common affix.
        /// </summary>
        internal static void FindCommonSphereAffix(UiText? text, SphereGridBoard board, out string prefix, out string suffix)
        {
            prefix = "";
            suffix = "";
            if (text == null || board == null) return;

            int n = Math.Min(board.SphereCount, SphereGridBoard.MaxSpheres);
            for (int pass = 0; pass < 2; pass++)
            {
                string? first = null;
                string suf = "";
                string pre = "";
                int distinctCount = 0;
                for (int i = 0; i < n; i++)
                {
                    BoardSphere sp = board.Spheres[i];
                    if (pass == 0 && !sp.IsOrdinaryActivator) continue;
                    string name = SafeKernelName(text, sp.ItemId);
                    if (string.IsNullOrEmpty(name)) continue;
                    if (first == null)
                    {
                        first = name;
                        distinctCount = 1;
                    }
                    else if (!string.Equals(first, name, StringComparison.Ordinal))
                    {
                        if (distinctCount == 1)
                        {
                            suf = CommonBoundarySuffix(first, name);
                            pre = CommonBoundaryPrefix(first, name);
                        }
                        else
                        {
                            if (suf.Length > 0) suf = CommonBoundarySuffix(suf, name);
                            if (pre.Length > 0) pre = CommonBoundaryPrefix(pre, name);
                        }
                        distinctCount++;
                    }
                }
                if (distinctCount >= 2)
                {
                    if (suf.Length >= pre.Length && suf.Length >= 2)
                        suffix = suf;
                    else if (pre.Length >= 2)
                        prefix = pre;
                    return;
                }
            }
        }

        /// <summary>
        /// Derives a compact, readable chip tag from the game's runtime item name (abbreviated like the basic
        /// <c>Pwr / Mna / Spd / Abl / Frt</c> chips) with zero hardcoded game text.
        /// </summary>
        internal static string ShortTag(string? fullName, in BoardSphere sp, string commonPrefix, string commonSuffix)
        {
            if (string.IsNullOrEmpty(fullName))
                return $"#{sp.ItemId:x}";

            string stem = fullName!.Trim();
            if (commonSuffix.Length > 0 && stem.Length > commonSuffix.Length
                && stem.EndsWith(commonSuffix, StringComparison.OrdinalIgnoreCase))
            {
                stem = stem.Substring(0, stem.Length - commonSuffix.Length).Trim();
            }
            else if (commonPrefix.Length > 0)
            {
                stem = StripCommonPrefix(stem, commonPrefix);
            }
            stem = stem.TrimEnd('.', '-', ' ');
            if (stem.Length == 0)
                stem = fullName.Trim();

            // Key spheres: extract the level token + digit (e.g. "Lv. 1 Key" -> "Lv1", "Ｌｖ．１キー" -> "Lv1").
            if (sp.IsKeySphere)
            {
                string? keyTag = ExtractKeyTag(stem);
                if (!string.IsNullOrEmpty(keyTag)) return keyTag!;
            }

            // Already short (e.g. "HP", "MP", "Luck", "Warp", or 2-4 char CJK stems): keep verbatim.
            if (stem.Length <= 4)
                return stem;

            // Multi-word stem (e.g. "Wht Magic" -> "WhtM", "Blk Magic" -> "BlkM", "Magic Def" -> "MDef").
            int spaceIdx = stem.IndexOf(' ');
            if (spaceIdx > 0 && spaceIdx < stem.Length - 1)
            {
                string w0 = stem.Substring(0, spaceIdx).TrimEnd('.', '-');
                int w1Start = spaceIdx + 1;
                while (w1Start < stem.Length && stem[w1Start] == ' ') w1Start++;
                if (w0.Length > 0 && w1Start < stem.Length)
                {
                    int w1End = stem.IndexOf(' ', w1Start);
                    string w1 = (w1End > w1Start ? stem.Substring(w1Start, w1End - w1Start) : stem.Substring(w1Start))
                        .TrimEnd('.', '-');
                    if (w1.Length > 0)
                    {
                        if (w0.Length <= 3)
                            return w0 + char.ToUpperInvariant(w1[0]);
                        int take = Math.Min(3, w1.Length);
                        return char.ToUpperInvariant(w0[0]) + w1.Substring(0, take);
                    }
                }
            }

            // Wide / CJK single stem > 4 chars: keep first 4 characters intact.
            if (ContainsWideScript(stem))
                return stem.Substring(0, Math.Min(4, stem.Length));

            // Single Latin word > 4 chars (including accented Latin letters): first 3 chars.
            return stem.Substring(0, 3);
        }

        private static string StripCommonPrefix(string stem, string commonPrefix)
        {
            if (stem.Length > commonPrefix.Length
                && stem.StartsWith(commonPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return stem.Substring(commonPrefix.Length).Trim();
            }

            // Multi-word activator prefixes (e.g. Spanish "Esfera de ") may include a preposition that
            // other spheres omit ("Esfera Def. física"). Fall back to earlier word boundaries inside the
            // discovered prefix so the sphere noun itself is still stripped cleanly.
            for (int i = commonPrefix.Length - 2; i >= 2; i--)
            {
                char ch = commonPrefix[i];
                if (ch != ' ' && ch != '-') continue;
                int subLen = i + 1;
                if (stem.Length > subLen
                    && string.Compare(stem, 0, commonPrefix, 0, subLen, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return stem.Substring(subLen).Trim();
                }
            }
            return stem;
        }

        private static char FoldFullWidthAscii(char c)
        {
            if (c >= '\uFF01' && c <= '\uFF5E') return (char)(c - 0xFEE0);
            if (c == '\u3000') return ' ';
            return c;
        }

        private static string? ExtractKeyTag(string stem)
        {
            int digitIdx = -1;
            char digitCh = '\0';
            for (int i = 0; i < stem.Length; i++)
            {
                char fc = FoldFullWidthAscii(stem[i]);
                if (fc >= '0' && fc <= '9')
                {
                    digitIdx = i;
                    digitCh = fc;
                    break;
                }
            }
            if (digitIdx < 0) return null;

            // Scan backwards from the digit over ASCII/full-width spaces/dots/hyphens to find the preceding token
            // (e.g. "Lv", "Niv", "nv", "Ｌｖ").
            int end = digitIdx - 1;
            while (end >= 0)
            {
                char fc = FoldFullWidthAscii(stem[end]);
                if (fc == ' ' || fc == '.' || fc == '-') end--;
                else break;
            }
            if (end >= 0)
            {
                int start = end;
                while (start > 0 && char.IsLetter(FoldFullWidthAscii(stem[start - 1]))) start--;
                int len = end - start + 1;
                if (len > 0)
                {
                    int take = Math.Min(3, len);
                    char[] buf = new char[take + 1];
                    for (int k = 0; k < take; k++)
                        buf[k] = FoldFullWidthAscii(stem[start + k]);
                    buf[take] = digitCh;
                    return new string(buf);
                }
            }
            return digitCh.ToString();
        }

        private static string CommonBoundarySuffix(string a, string b)
        {
            int ia = a.Length - 1;
            int ib = b.Length - 1;
            int matched = 0;
            while (ia >= 0 && ib >= 0 && a[ia] == b[ib])
            {
                matched++;
                ia--;
                ib--;
            }
            if (matched < 2) return "";
            string raw = a.Substring(a.Length - matched);
            // Snap to a word boundary (space or hyphen) or a non-ASCII script boundary so partial letters
            // from unrelated stems (e.g. "l" in "Special"/"Skill") are never stripped.
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (ch == ' ' || ch == '-' || ch > 127)
                {
                    string candidate = raw.Substring(i);
                    return candidate.Length >= 2 ? candidate : "";
                }
            }
            return "";
        }

        private static string CommonBoundaryPrefix(string a, string b)
        {
            int limit = Math.Min(a.Length, b.Length);
            int matched = 0;
            while (matched < limit && a[matched] == b[matched]) matched++;
            if (matched < 2) return "";
            string raw = a.Substring(0, matched);
            for (int i = raw.Length - 1; i >= 1; i--)
            {
                char ch = raw[i];
                if (ch == ' ' || ch == '-' || ch > 127)
                {
                    string candidate = raw.Substring(0, i + 1);
                    return candidate.Length >= 2 ? candidate : "";
                }
            }
            return "";
        }

        private static bool ContainsWideScript(string s)
        {
            for (int i = 0; i < s.Length; i++)
                if (s[i] >= '\u1100') return true;
            return false;
        }
    }
}
