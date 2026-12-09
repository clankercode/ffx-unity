#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B80 (the owner, 2026-12-06: "When changing weapons in battle, we should show a small comparison pane
    /// between currently equiped and what's selected"): a small panel beside the battle's command window while its
    /// Weapon or Armor list is open. Two columns, the piece worn ("Equipped") and the piece under the cursor, named
    /// from the game's own text; their auto-abilities row by row, the ones the selected piece adds marked +, the ones
    /// it drops −, the ones both have plain, empty slots as empty slots; for weapons the power and crit bonus when they
    /// differ and an unusual damage formula in plain words. On the worn piece itself it says so instead. Its size never
    /// changes while the cursor moves (every row is always laid out), and its texts change only when the comparison
    /// does (<see cref="GearCompareModel.From"/>).
    /// </summary>
    internal sealed class GearComparePane
    {
        internal const float Width = 360, Gap = 12;
        private readonly VisualElement _root, _selectedColumn;
        private readonly Label _wornHead, _selectedHead, _wornName, _selectedName, _onWorn, _stats, _formula;
        private readonly Label[] _worn = new Label[GearCompareModel.Rows], _selected = new Label[GearCompareModel.Rows];
        private readonly GearCompareModel _model = new();
        private string? _language;
        private bool _classic, _shown;

        internal GearCompareModel Model => _model;
        internal VisualElement Root => _root;
        internal bool Shown => _shown;
        /// <summary>For the checks: what the pane draws, column by column (names, then each row's text).</summary>
        internal string WornText(int row) => _worn[row].text;
        internal string SelectedText(int row) => _selected[row].text;
        internal string WornName => _wornName.text;
        internal string SelectedName => _selectedName.text;
        internal string OnWornText => _onWorn.style.display == DisplayStyle.None ? "" : _onWorn.text;
        internal string StatsText => _stats.style.visibility == Visibility.Hidden ? "" : _stats.text;
        internal string FormulaText => _formula.style.visibility == Visibility.Hidden ? "" : _formula.text;
        /// <summary>For the cost check: times the texts were set (a change of comparison), not frames drawn.</summary>
        internal static int Refreshes;
        /// <summary>For the cost check: <see cref="Off"/> keeps the pane hidden; <see cref="Ticks"/> sums its own code.</summary>
        internal static bool Off, Measure;
        internal static long Ticks;

        internal GearComparePane(VisualElement safe, VisualElement root)
        {
            var sheet = Resources.Load<StyleSheet>("ffxu-gear-compare");
            if (sheet != null && !root.styleSheets.Contains(sheet)) root.styleSheets.Add(sheet);
            _root = new VisualElement { name = "gear-compare", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("gear-compare");
            // placed like the battle's other panels: absolute in the safe area, whatever the style sheet says
            _root.style.position = Position.Absolute;
            _root.style.width = Width;
            safe.Add(_root);
            var columns = new VisualElement { pickingMode = PickingMode.Ignore };
            columns.AddToClassList("gc-columns");
            _root.Add(columns);
            var wornColumn = Column(columns, out _wornHead, out _wornName, _worn);
            _selectedColumn = Column(columns, out _selectedHead, out _selectedName, _selected);
            wornColumn.AddToClassList("gc-column-worn");
            _selectedColumn.AddToClassList("gc-column-selected");
            Ui.Text(_wornHead, "Equipped");
            Ui.Text(_selectedHead, "Selected");
            _onWorn = Ui.Label(_selectedColumn, "gc-on-worn", "Equipped");
            _onWorn.style.position = Position.Absolute;
            _stats = Ui.Label(_root, "gc-stats");
            _formula = Ui.Label(_root, "gc-formula");
            Ui.Show(_root, false);
        }

        private static VisualElement Column(VisualElement parent, out Label head, out Label name, Label[] rows)
        {
            var c = new VisualElement { pickingMode = PickingMode.Ignore };
            c.AddToClassList("gc-column");
            parent.Add(c);
            head = Ui.Label(c, "gc-head");
            name = Ui.Label(c, "gc-name");
            for (int i = 0; i < rows.Length; i++) rows[i] = Ui.Label(c, "gc-row");
            return c;
        }

        /// <summary>Hides the pane (no gear list open, a target being picked, the window shut).</summary>
        internal void Hide()
        {
            if (!_shown && _root.resolvedStyle.display == DisplayStyle.None) return;
            _shown = false;
            Ui.Show(_root, false);
        }

        /// <summary>
        /// Shows the comparison <paramref name="c"/> beside the command window <paramref name="panel"/> (both in the
        /// battle's safe area, the window at its bottom-left corner).
        /// </summary>
        internal void Render(GearCompare c, UiText text, VisualElement panel, VisualElement help, bool classic)
        {
            if (Off) { Hide(); return; }
            if (!Measure) { Draw(c, text, panel, help, classic); return; }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Draw(c, text, panel, help, classic);
            Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        private void Draw(GearCompare c, UiText text, VisualElement panel, VisualElement help, bool classic)
        {
            bool changed = _model.From(c);
            if (classic != _classic) { _classic = classic; _root.EnableInClassList("gc-classic", classic); }
            if (!_model.Shown) { Hide(); return; }
            if (changed || !ReferenceEquals(_language, text.Language)) Fill(text);
            // not shown until it has a place (the window laid out): never a frame at the corner
            if (!Place(panel, help))
            {
                // no place yet (or none clear): hidden, though it stays laid out to measure its height
                if (_shown) { _shown = false; _root.style.visibility = Visibility.Hidden; }
                return;
            }
            if (!_shown) { _shown = true; Ui.Show(_root, true); }
        }

        /// <summary>How the pane was last placed, for the checks: "beside", "raised", "above" (with " N%" when shrunk), or "none".</summary>
        internal string Placement { get; private set; } = "";
        private VisualElement? _party, _ctb;

        /// <summary>
        /// The pane's place in the safe area (<see cref="GearPlacement.Fit"/>), from the window, the help box, the party
        /// panel and the CTB bar as laid out. Nothing until the window has been laid out; hidden (false) when no place
        /// is clear of them, rather than covering one.
        /// </summary>
        private bool Place(VisualElement panel, VisualElement help)
        {
            var safe = _root.parent;
            if (safe == null) return false;
            float safeWidth = safe.resolvedStyle.width, safeHeight = safe.resolvedStyle.height, height = _root.resolvedStyle.height;
            var window = panel.layout;
            if (float.IsNaN(safeWidth) || safeWidth <= 0 || float.IsNaN(window.width) || window.width <= 0) return false;
            // before its first layout the pane's own height is unknown: lay it out hidden first
            if (float.IsNaN(height) || height <= 0) { _root.style.visibility = Visibility.Hidden; Ui.Show(_root, true); return false; }
            _party ??= safe.Q("battle-party");
            _ctb ??= safe.Q(className: "ctb-bar");
            var fit = GearPlacement.Fit(new Vector2(safeWidth, safeHeight), new Vector2(Width, height), BattleLayout.Margin, Gap,
                window, BoxIfShown(help), BoxIfShown(_party), BoxIfShown(_ctb));
            // nowhere fits (a small or 4:3 window): hidden, never left at its last place over the turn order
            if (fit == null)
            {
                Placement = "none";
                if (_root.style.visibility.keyword != StyleKeyword.Undefined || _root.style.visibility.value != Visibility.Hidden)
                    _root.style.visibility = Visibility.Hidden;
                return false;
            }
            if (_root.style.visibility.keyword != StyleKeyword.Null) _root.style.visibility = StyleKeyword.Null;
            var (pos, scale, where) = fit.Value;
            if (_root.style.left.value.value != pos.x) _root.style.left = pos.x;
            if (_root.style.top.value.value != pos.y) _root.style.top = pos.y;
            if (_root.style.bottom.keyword != StyleKeyword.Auto) _root.style.bottom = StyleKeyword.Auto;
            var want = new Scale(new Vector3(scale, scale, 1));
            if (_root.style.scale.value.value != want.value)
            {
                _root.style.transformOrigin = new TransformOrigin(0, 0);
                _root.style.scale = want;
            }
            Placement = where;
            return true;
        }

        /// <summary>An element's box in its parent (the safe area), or an empty one when it isn't shown.</summary>
        private static Rect BoxIfShown(VisualElement? e) =>
            e == null || e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden
            || float.IsNaN(e.layout.width) ? Rect.zero : e.layout;

        private void Fill(UiText text)
        {
            Refreshes++;
            _language = text.Language;
            var m = _model;
            Ui.Text(_wornName, m.HasWorn ? text.GearName(m.WornName) : "—");
            Ui.Text(_selectedName, m.OnWorn ? "" : m.HasSelected ? text.GearName(m.SelectedName) : "—");
            for (int i = 0; i < GearCompareModel.Rows; i++)
            {
                Row(_worn[i], m.Worn[i], text);
                Row(_selected[i], m.OnWorn ? default : m.Selected[i], text);
            }
            // on the worn piece itself: no comparison, the right column says so
            Ui.Show(_onWorn, m.OnWorn);
            _selectedHead.style.visibility = m.OnWorn ? Visibility.Hidden : Visibility.Visible;
            // the weapon's stats when they differ (an armour's crit bonus too), always one line high
            string stats = "";
            if (m.PowerDiffers) stats = $"Power  {m.WornPower} → {m.SelectedPower}";
            if (m.CritDiffers) stats += (stats.Length > 0 ? "     " : "") + $"Crit  {m.WornCrit} → {m.SelectedCrit}";
            Ui.Text(_stats, stats.Length > 0 ? stats : " ");
            _stats.style.visibility = stats.Length > 0 ? Visibility.Visible : Visibility.Hidden;
            _stats.EnableInClassList("gc-up", m.StatsUp);
            string formula = m.FormulaLine;
            Ui.Text(_formula, formula.Length > 0 ? formula : " ");
            _formula.style.visibility = formula.Length > 0 ? Visibility.Visible : Visibility.Hidden;
        }

        private static void Row(Label label, GearCompareModel.Cell cell, UiText text)
        {
            string name = GearPiece.Empty(cell.Ability) ? "" : text.Kernel(cell.Ability);
            string shown = cell.Mark switch
            {
                GearCompareModel.Mark.Added => "+ " + name,
                GearCompareModel.Mark.Dropped => "− " + name,
                GearCompareModel.Mark.EmptySlot => "· empty slot",
                GearCompareModel.Mark.NoSlot => " ",
                _ => name.Length > 0 ? "  " + name : " ",
            };
            Ui.Text(label, shown);
            label.EnableInClassList("gc-added", cell.Mark == GearCompareModel.Mark.Added);
            label.EnableInClassList("gc-dropped", cell.Mark == GearCompareModel.Mark.Dropped);
            label.EnableInClassList("gc-empty", cell.Mark == GearCompareModel.Mark.EmptySlot);
        }
    }
}
