#nullable enable
using System.Collections.Generic;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>One amount bucket inside a stat type (e.g. Strength +4: 12/40 activated).</summary>
    internal sealed class SphereStatAmount
    {
        internal int DisplayAmount;
        internal int Total;
        internal int Activated;
    }

    /// <summary>One row type in the grid statistics (a stat, an ability colour, a lock level, ...).</summary>
    internal sealed class SphereStatType
    {
        internal string Name = "";
        internal int Total;
        internal int Activated;
        internal int StatLeft;
        internal readonly List<SphereStatAmount> Amounts = new List<SphereStatAmount>();
    }

    /// <summary>
    /// Lane B515: read-only completionist statistics over a <see cref="SphereGridBoard"/> snapshot.
    /// Pure: no game writes, no per-frame use (callers compute only when board/character changes).
    /// Player-filled provenance limit: the save/snapshot stores only each node's CURRENT kind, so a
    /// node made by a creation sphere cannot be told apart with certainty from an original node of the
    /// same kind. <see cref="PlayerFilledMax"/> therefore counts nodes whose kind index is one of the
    /// ten creation-sphere target kinds (an upper bound, labelled "at most" everywhere it is shown).
    /// </summary>
    internal sealed class SphereGridStats
    {
        // Kind indices a creation sphere can write into an empty node (ff33 research SPECIAL_PANELS:
        // Luck, HP, MP, then the eight stat spheres, all top amounts).
        private static readonly int[] s_creationKinds = { 0x19, 0x23, 0x24, 0x05, 0x09, 0x0d, 0x11, 0x15, 0x1d, 0x21 };

        internal int Character;
        internal int TotalNodes;
        internal int ActivatedByCharacter;
        internal int ActivatedByAnyone;
        internal int EmptyNodes;
        internal int PlayerFilledMax;
        internal readonly int[] Locks = new int[5];
        internal readonly int[] KeysHeld = new int[5];
        internal readonly List<SphereStatType> Types = new List<SphereStatType>();

        internal double ActivatedPercent => TotalNodes == 0 ? 0.0 : 100.0 * ActivatedByCharacter / TotalNodes;
        internal int RemainingForCharacter => TotalNodes - ActivatedByCharacter;
        internal string PlayerFilledNote =>
            "Sphere-made nodes are counted at most: the snapshot keeps only each node's current kind, " +
            "so a sphere-made node cannot be told apart for certain from an original node of the same kind.";

        internal SphereStatType? FindType(string name)
        {
            for (int i = 0; i < Types.Count; i++)
                if (Types[i].Name == name) return Types[i];
            return null;
        }

        private SphereStatType Type(string name)
        {
            var t = FindType(name);
            if (t == null) { t = new SphereStatType { Name = name }; Types.Add(t); }
            return t;
        }

        internal static SphereGridStats Compute(SphereGridBoard board, int chr)
        {
            var s = new SphereGridStats { Character = chr };
            if (board == null) return s;

            // Fixed display order; amounts are discovered from the kind table, never hard-coded.
            string[] statOrder = { "HP", "MP", "Strength", "Defense", "Magic", "Magic Def", "Agility", "Luck", "Evasion", "Accuracy" };
            for (int i = 0; i < statOrder.Length; i++) s.Type(statOrder[i]);
            var abilities = s.Type("Abilities");
            s.Type("White Magic"); s.Type("Black Magic"); s.Type("Skill"); s.Type("Special");
            for (int lvl = 1; lvl <= 4; lvl++) s.Type("Lv." + lvl + " Lock");
            s.Type("Empty");
            var filled = s.Type("Sphere-made (at most)");

            SphereGridPlanner.CountLocksAndKeys(board, out int[] locks, out int[] held);
            for (int lvl = 0; lvl < 5; lvl++) { s.Locks[lvl] = locks[lvl]; s.KeysHeld[lvl] = held[lvl]; }

            for (int i = 0; i < board.NodeCount; i++)
            {
                var node = board.Nodes[i];
                if (!node.Valid) continue;
                if (!board.TryGetExactKind(node.Kind, out var kind)) continue;
                s.TotalNodes++;
                bool mine = node.IsActivatedBy(chr);
                if (mine) s.ActivatedByCharacter++;
                if ((node.ActMask & 0x7f) != 0) s.ActivatedByAnyone++;

                bool creation = false;
                for (int c = 0; c < s_creationKinds.Length; c++)
                    if (node.Kind == s_creationKinds[c]) { creation = true; break; }
                if (creation)
                {
                    s.PlayerFilledMax++;
                    filled.Total++;
                    if (mine) filled.Activated++;
                }

                if (kind.IsLock)
                {
                    int lvl = kind.LockLevel;
                    if (lvl >= 1 && lvl <= 4)
                    {
                        var t = s.Type("Lv." + lvl + " Lock");
                        t.Total++;
                        if (mine) t.Activated++;
                    }
                    continue;
                }
                if (kind.IsAbility)
                {
                    abilities.Total++;
                    if (mine) abilities.Activated++;
                    string colour;
                    switch (kind.Glyph)
                    {
                        case 0x0c: colour = "White Magic"; break;
                        case 0x0d: colour = "Black Magic"; break;
                        case 0x0e: colour = "Skill"; break;
                        case 0x0f: colour = "Special"; break;
                        default: colour = "Abilities"; break;
                    }
                    if (colour != "Abilities")
                    {
                        var t = s.Type(colour);
                        t.Total++;
                        if (mine) t.Activated++;
                    }
                    continue;
                }
                if (kind.IsEmpty)
                {
                    s.EmptyNodes++;
                    var t = s.Type("Empty");
                    t.Total++;
                    if (mine) t.Activated++;
                    continue;
                }
                string stat = kind.StatName();
                var st = s.FindType(stat);
                if (st == null) continue;
                // Amount-0 stat kinds grant nothing (BoardKind.HasBasicGain excludes them); never bucket a "+0".
                if (kind.DisplayAmount <= 0) continue;
                st.Total++;
                if (mine) st.Activated++;
                else st.StatLeft += kind.DisplayAmount;
                int amt = kind.DisplayAmount;
                SphereStatAmount? bucket = null;
                for (int a = 0; a < st.Amounts.Count; a++)
                    if (st.Amounts[a].DisplayAmount == amt) { bucket = st.Amounts[a]; break; }
                if (bucket == null)
                {
                    bucket = new SphereStatAmount { DisplayAmount = amt };
                    int at = st.Amounts.Count;
                    while (at > 0 && st.Amounts[at - 1].DisplayAmount > amt) at--;
                    st.Amounts.Insert(at, bucket);
                }
                bucket.Total++;
                if (mine) bucket.Activated++;
            }
            return s;
        }
    }
}
