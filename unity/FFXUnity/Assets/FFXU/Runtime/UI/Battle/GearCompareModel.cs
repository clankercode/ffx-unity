#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B80: what the gear comparison pane shows, worked out from the battle view's <see cref="GearCompare"/>
    /// without any text (the pane names the ids): the auto-abilities of the piece worn and of the piece under the
    /// cursor side by side, each row marked as the selected piece adds it, drops it or keeps it, empty slots kept as
    /// empty slots; for weapons the power and crit bonus when they differ and the damage formula when it isn't the
    /// usual one.
    /// </summary>
    public sealed class GearCompareModel
    {
        /// <summary>The most ability rows a piece can have (four slots).</summary>
        public const int Rows = 4;

        public enum Mark { None, Kept, Added, Dropped, EmptySlot, NoSlot }

        /// <summary>A row of one column: an auto-ability id (or none) and how it compares.</summary>
        public struct Cell
        {
            public int Ability;
            public Mark Mark;
        }

        /// <summary>The pane is shown (a gear list is open with its cursor on a piece or a free slot of one).</summary>
        public bool Shown;
        /// <summary>0 weapon, 1 armour.</summary>
        public int Kind;
        /// <summary>The cursor is on the piece worn: the pane says so instead of comparing it with itself.</summary>
        public bool OnWorn;
        public bool HasWorn, HasSelected;
        /// <summary>The names' keys (<see cref="UiText.GearName"/>), -1 none.</summary>
        public long WornName = -1, SelectedName = -1;
        public readonly Cell[] Worn = new Cell[Rows], Selected = new Cell[Rows];
        /// <summary>Weapons: the stats compared, shown only when they differ (or the formula is unusual).</summary>
        public int WornPower, SelectedPower, WornCrit, SelectedCrit, WornFormula, SelectedFormula;
        public bool PowerDiffers, CritDiffers;
        /// <summary>The selected piece's (or, on the worn one, the worn piece's) unusual damage formula; 0 none.</summary>
        public int UnusualFormula;
        /// <summary>The worn piece's formula differs from the selected one's and is unusual itself (it would be lost).</summary>
        public int LostFormula;

        /// <summary>The stats line is "better": something shown goes up and nothing shown goes down.</summary>
        public bool StatsUp
        {
            get
            {
                int power = PowerDiffers ? Math.Sign(SelectedPower - WornPower) : 0, crit = CritDiffers ? Math.Sign(SelectedCrit - WornCrit) : 0;
                return power >= 0 && crit >= 0 && power + crit > 0;
            }
        }

        /// <summary>
        /// The formula line: the selected piece's unusual formula, and the worn one's as lost when it differs and is
        /// unusual too (both when both are); empty for the usual one.
        /// </summary>
        public string FormulaLine
        {
            get
            {
                string gained = UnusualFormula != 0 ? FormulaWords(UnusualFormula) ?? "" : "";
                string lost = LostFormula != 0 ? "Loses: " + FormulaWords(LostFormula) : "";
                return gained.Length > 0 && lost.Length > 0 ? gained + " · " + lost : gained.Length > 0 ? gained : lost;
            }
        }

        /// <summary>Fills the model from the view's comparison. False when nothing changed since the last call.</summary>
        public bool From(GearCompare c)
        {
            if (_seenOnce && c.SameAs(_seen)) return false;
            _seenOnce = true;
            _seen.CopyFrom(c);
            Shown = c.Open && (c.HasSelected || c.HasWorn);
            Kind = c.Kind;
            OnWorn = c.OnWorn;
            HasWorn = c.HasWorn; HasSelected = c.HasSelected;
            WornName = c.HasWorn ? c.Worn.Name : -1;
            SelectedName = c.HasSelected ? c.Selected.Name : -1;
            Fill(Worn, c.HasWorn ? c.Worn : null, c.HasSelected && !c.OnWorn ? c.Selected : null, Mark.Dropped);
            Fill(Selected, c.HasSelected ? c.Selected : null, c.HasWorn && !c.OnWorn ? c.Worn : null, Mark.Added);
            WornPower = c.HasWorn ? c.Worn.Power : 0; SelectedPower = c.HasSelected ? c.Selected.Power : 0;
            WornCrit = c.HasWorn ? c.Worn.Crit : 0; SelectedCrit = c.HasSelected ? c.Selected.Crit : 0;
            WornFormula = c.HasWorn ? c.Worn.Formula : 0; SelectedFormula = c.HasSelected ? c.Selected.Formula : 0;
            bool both = c.HasWorn && c.HasSelected && !c.OnWorn;
            PowerDiffers = both && Kind == GearPiece.Weapon && WornPower != SelectedPower;
            CritDiffers = both && WornCrit != SelectedCrit;
            int shownFormula = c.HasSelected ? SelectedFormula : WornFormula;
            UnusualFormula = Kind == GearPiece.Weapon && Unusual(shownFormula) ? shownFormula : 0;
            LostFormula = both && Kind == GearPiece.Weapon && WornFormula != SelectedFormula && Unusual(WornFormula) ? WornFormula : 0;
            return true;
        }

        private readonly GearCompare _seen = new();
        private bool _seenOnce;

        /// <summary>
        /// One column: the piece's four slots in order. An ability the other piece lacks is <paramref name="unique"/>
        /// (added on the selected side, dropped on the worn side); one both have is kept. A slot beyond the piece's
        /// slot count is no slot at all; an empty one within it is an empty slot.
        /// </summary>
        private static void Fill(Cell[] column, GearPiece? piece, GearPiece? other, Mark unique)
        {
            for (int i = 0; i < Rows; i++)
            {
                if (piece == null) { column[i] = new Cell { Ability = GearPiece.EmptyAbility, Mark = Mark.None }; continue; }
                int a = piece.Abilities[i];
                if (GearPiece.Empty(a))
                {
                    // the game gives a piece up to four slots; a slot past its count can't take an ability
                    column[i] = new Cell { Ability = GearPiece.EmptyAbility, Mark = i < Math.Max(piece.Slots, Filled(piece)) ? Mark.EmptySlot : Mark.NoSlot };
                    continue;
                }
                column[i] = new Cell { Ability = a, Mark = other == null ? Mark.None : other.Has(a) ? Mark.Kept : unique };
            }
        }

        private static int Filled(GearPiece p)
        {
            int n = 0;
            for (int i = 0; i < Rows; i++) if (!GearPiece.Empty(p.Abilities[i])) n = i + 1;
            return n;
        }

        /// <summary>
        /// Damage formulas a weapon can carry (the actor's <c>+0x5c1</c>, ffx-rust's <c>ffx_battle::damage</c>): 1 is
        /// the usual one (strength against defence), and 0 (nothing set) counts as usual too.
        /// </summary>
        public static bool Unusual(int formula) => formula > GearPiece.UsualFormula;

        /// <summary>
        /// An unusual weapon formula in plain words (ffx-rust's <c>formula_damage</c>, by number); English, as
        /// FFXU's own battle labels are. Null for the usual one.
        /// </summary>
        public static string? FormulaWords(int formula) => formula switch
        {
            2 => "Ignores defence",
            3 => "Magic damage",
            4 => "Magic, ignores magic defence",
            5 => "Damage by the target's HP",
            6 => "Fixed damage",
            7 => "Heals by magic",
            8 => "Damage by the target's max HP",
            9 => "Fixed damage, varies",
            10 => "Damage by the target's max MP",
            11 => "Damage by the target's CTB",
            12 => "Damage by the target's MP",
            13 => "Damage by the target's turn wait",
            0xe => "Strength only, ignores defence",
            0xf => "Magic, ignores magic defence",
            0x10 => "Damage by the wearer's max HP",
            0x11 => "Stronger at full HP",
            0x12 => "Stronger at full MP",
            0x13 => "Stronger at low HP",
            0x14 => "Magic only, ignores magic defence",
            0x15 => "Damage by gil",
            0x16 => "Damage by kills",
            0x17 => "Always 9999 damage",
            _ => Unusual(formula) ? $"Damage formula {formula}" : null,
        };

        /// <summary>For the checks and the log: a column's abilities as ids with their marks.</summary>
        public static string Describe(Cell[] column)
        {
            var parts = new List<string>(Rows);
            foreach (var c in column)
                parts.Add(c.Mark switch
                {
                    Mark.EmptySlot => "empty",
                    Mark.NoSlot => "-",
                    Mark.Added => $"+{c.Ability:x4}",
                    Mark.Dropped => $"-{c.Ability:x4}",
                    _ => GearPiece.Empty(c.Ability) ? "" : $"{c.Ability:x4}",
                });
            return string.Join(",", parts);
        }
    }

    /// <summary>
    /// Lane B80: where the gear pane goes in the battle's safe area, from the boxes already there (top-left origin,
    /// panel units). The places in order: right of the command window with bottom edges level; the same x just above
    /// the party panel (over the field); above the help box, left edges level with the window. The first clear of the
    /// window, the help box, the party panel and the CTB bar (with a gap) at full size wins; else each again at 90%, 80%
    /// and 70%; else none (the pane hides rather than covering one).
    /// </summary>
    public static class GearPlacement
    {
        private static readonly string[,] Names =
        {
            { "beside", "raised", "above" }, { "beside 90%", "raised 90%", "above 90%" },
            { "beside 80%", "raised 80%", "above 80%" }, { "beside 70%", "raised 70%", "above 70%" },
        };

        public static (UnityEngine.Vector2 Pos, float Scale, string Where)? Fit(UnityEngine.Vector2 safe,
            UnityEngine.Vector2 pane, float margin, float gap, UnityEngine.Rect window, UnityEngine.Rect help,
            UnityEngine.Rect party, UnityEngine.Rect ctb)
        {
            // no allocation: it runs every frame the list is open
            for (int step = 0; step < Names.GetLength(0); step++)
            {
                float scale = 1f - 0.1f * step, w = pane.x * scale, h = pane.y * scale;
                for (int spot = 0; spot < 3; spot++)
                {
                    float x = spot == 2 ? window.xMin : window.xMax + gap;
                    float y = spot switch
                    {
                        0 => safe.y - margin - h,
                        1 => (party.height > 0 ? party.yMin : safe.y - margin) - gap - h,
                        _ => (help.height > 0 ? help.yMin : window.yMin) - gap - h,
                    };
                    var box = new UnityEngine.Rect(x, y, w, h);
                    if (box.xMin < margin - 0.5f || box.yMin < margin - 0.5f || box.xMax > safe.x - margin + 0.5f
                        || box.yMax > safe.y - margin + 0.5f) continue;
                    if (Hits(box, window, gap) || Hits(box, help, gap) || Hits(box, party, gap) || Hits(box, ctb, gap))
                        continue;
                    return (new UnityEngine.Vector2(x, y), scale, Names[step, spot]);
                }
            }
            return null;
        }

        /// <summary>The box comes within <paramref name="gap"/> of another (an empty one never counts).</summary>
        private static bool Hits(UnityEngine.Rect box, UnityEngine.Rect other, float gap) =>
            other.width > 0 && other.height > 0
            && box.xMin < other.xMax + gap - 0.5f && box.xMax > other.xMin - gap + 0.5f
            && box.yMin < other.yMax + gap - 0.5f && box.yMax > other.yMin - gap + 0.5f;
    }
}
