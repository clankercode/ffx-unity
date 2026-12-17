// FFXU (lane B453, esc-menu-shell): the window shell's parts that FFXU's own windows share: the breadcrumb with Back and
// Close at the top, and the key help as key badges at the bottom.
#nullable enable
using System;
using System.Text;
using UnityEngine;
using FFXU.Runtime.UI.Text;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>One key in a window's key help: its badge, the words after it, and what a click on it does (null: not
    /// clickable). Built once (static or per view), never per frame.</summary>
    internal sealed class KeyHint
    {
        internal readonly string Key, Words;
        internal readonly Action? Click;
        internal KeyHint(string key, string words, Action? click = null) { Key = key; Words = words; Click = click; }
    }

    /// <summary>
    /// Lane B453: a window's key help as key badges (the owner, 2026-12-16: "the keys are all using an ugly [xyz] text way
    /// of showing the keys, instead of our newer pretty way"). The badge is the key's name as <see cref="ButtonGlyphs"/>
    /// names it on the keyboard or the pad; a hint that means an action (Back, Close, Confirm) takes a click. The row is
    /// built at start-up with room for <paramref name="capacity"/> hints; <see cref="Show"/> writes only what changed and
    /// returns at once when it is given the array it already shows, so presenting a page again allocates nothing.
    /// </summary>
    internal sealed class KeyBadgeRow
    {
        /// <summary>The row of hints (class <c>key-hints</c>, plus the caller's class).</summary>
        internal readonly VisualElement Root;
        private readonly VisualElement[] _items;
        private readonly Label[] _keys, _words;
        private readonly Action?[] _clicks;
        private KeyHint[]? _shown;

        internal KeyBadgeRow(VisualElement parent, string style, int capacity)
        {
            Root = new VisualElement { name = "key-hints", pickingMode = PickingMode.Ignore };
            Root.AddToClassList("key-hints");
            if (style.Length != 0) Root.AddToClassList(style);
            parent.Add(Root);
            _items = new VisualElement[capacity];
            _keys = new Label[capacity];
            _words = new Label[capacity];
            _clicks = new Action?[capacity];
            for (int i = 0; i < capacity; i++)
            {
                int slot = i;
                var item = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicColor };
                item.AddToClassList("key-hint");
                var key = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                key.AddToClassList("key-badge");
                var words = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                words.AddToClassList("key-hint-words");
                item.Add(key); item.Add(words);
                item.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.button != 0 || _clicks[slot] is not { } click) return;
                    click();
                    e.StopPropagation();
                });
                Root.Add(item);
                Ui.Show(item, false);
                _items[i] = item; _keys[i] = key; _words[i] = words;
            }
        }

        /// <summary>Shows <paramref name="hints"/> (at most the row's capacity); the rest of the row is hidden.</summary>
        internal void Show(KeyHint[] hints)
        {
            if (ReferenceEquals(hints, _shown)) return;
            _shown = hints;
            for (int i = 0; i < _items.Length; i++)
            {
                bool on = i < hints.Length;
                Ui.Show(_items[i], on);
                if (!on) { _clicks[i] = null; continue; }
                var h = hints[i];
                Ui.Text(_keys[i], h.Key);
                Ui.Show(_keys[i], h.Key.Length != 0); // a hint without a key is words only ("Blank uses default")
                Ui.Text(_words[i], h.Words);
                _words[i].EnableInClassList("key-hint-words-only", h.Key.Length == 0);
                _clicks[i] = h.Click;
                bool click = h.Click != null;
                _items[i].pickingMode = click ? PickingMode.Position : PickingMode.Ignore;
                _items[i].EnableInClassList("key-hint-click", click);
            }
        }

        /// <summary>The hints shown, as text ("[Esc] Back    [↑↓] Select"), for the checks and the logs (allocates).</summary>
        internal string Text => Format(_shown);

        /// <summary>Hints as the old text line (the checks compare with it).</summary>
        internal static string Format(KeyHint[]? hints)
        {
            if (hints == null || hints.Length == 0) return "";
            var sb = new StringBuilder();
            foreach (var h in hints)
            {
                if (sb.Length != 0) sb.Append("    ");
                if (h.Key.Length != 0) sb.Append('[').Append(h.Key).Append("] ");
                sb.Append(h.Words);
            }
            return sb.ToString();
        }

        /// <summary>The hint at <paramref name="index"/> as shown (tests and the shell check).</summary>
        internal VisualElement Item(int index) => _items[index];
        internal int Count => _shown?.Length ?? 0;
        /// <summary>Tests: clicks the hint at <paramref name="index"/> as the mouse would.</summary>
        internal bool ClickForTest(int index)
        {
            if ((uint)index >= (uint)Count || _clicks[index] is not { } click) return false;
            click();
            return true;
        }

        // ---- the keys' names, from ButtonGlyphs (the pad's own names, the player's layout) ----

        /// <summary>The pad's Start (Xbox Menu, PlayStation Options), South (A / ×), East (B / ○), North (Y / Δ).</summary>
        internal static string PadStart(bool playStation) => ButtonGlyphs.PadName(0x10, playStation);
        internal static string PadSouth(bool playStation) => ButtonGlyphs.PadName(0x1000, playStation);
        internal static string PadEast(bool playStation) => ButtonGlyphs.PadName(0x2000, playStation);
        internal static string PadNorth(bool playStation) => ButtonGlyphs.PadName(0x8000, playStation);
        internal static string PadWest(bool playStation) => ButtonGlyphs.PadName(0x4000, playStation);
        internal const string DPad = "D-pad", UpDown = "↑↓", LeftRight = "←→", Esc = "Esc", Enter = "Enter", Tab = "Tab";
    }

    /// <summary>
    /// Lane B453: the shell's top row: a breadcrumb at the top left ("FFX|U › Settings", the levels the page is in,
    /// each a link to that level) and Back (←, hidden where there is nothing to go back to) and Close (×, the game goes on)
    /// at the top right, in the same place on every page (the owner, 2026-12-16: Close "should be somewhere the user
    /// expects it to mean 'this applies globally'"). The crumbs and the buttons go where each window wants them (the Esc
    /// menu: the crumbs in its rail where the wordmark was, the buttons in the box's corner). Written only on a change.
    /// Lane B495: the home crumb wears the project's name, stylized: the long form ("FFX|Unity") alone on the root
    /// page, the short form ("FFX|U") wherever another crumb follows it.
    /// </summary>
    internal sealed class ShellHeader
    {
        internal const int MaxCrumbs = 4;
        /// <summary>Lane B495: the project's name, stylized: the long form and the short one.</summary>
        internal const string HomeLong = "FFX|Unity", HomeShort = "FFX|U";
        internal const string BackGlyph = "←", CloseGlyph = "×";
        internal readonly VisualElement CrumbRow, Buttons;
        internal readonly Button BackButton, CloseButton;
        private readonly Label[] _crumbs = new Label[MaxCrumbs], _seps = new Label[MaxCrumbs - 1];
        private int _count = -1, _links = -1;
        /// <summary>A crumb was clicked: its index (0 = the home crumb).</summary>
        internal Action<int> CrumbClicked = _ => { };
        internal Action Back = () => { }, Close = () => { };

        internal ShellHeader(VisualElement crumbParent, VisualElement buttonParent, string closeName = "shell-close")
        {
            CrumbRow = new VisualElement { name = "shell-crumbs", pickingMode = PickingMode.Ignore };
            CrumbRow.AddToClassList("shell-crumbs");
            crumbParent.Add(CrumbRow);
            for (int i = 0; i < MaxCrumbs; i++)
            {
                if (i > 0)
                {
                    var sep = new Label("›") { enableRichText = false, pickingMode = PickingMode.Ignore };
                    sep.AddToClassList("shell-crumb-sep");
                    CrumbRow.Add(sep);
                    _seps[i - 1] = sep;
                }
                int index = i;
                var crumb = new Label(i == 0 ? HomeLong : "") { enableRichText = false, pickingMode = PickingMode.Position };
                crumb.usageHints = UsageHints.DynamicColor;
                crumb.AddToClassList("shell-crumb");
                crumb.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.button != 0 || index >= _links) return;
                    CrumbClicked(index);
                    e.StopPropagation();
                });
                CrumbRow.Add(crumb);
                _crumbs[i] = crumb;
            }
            Buttons = new VisualElement { name = "shell-buttons", pickingMode = PickingMode.Ignore };
            Buttons.AddToClassList("shell-buttons");
            buttonParent.Add(Buttons);
            BackButton = Button(Buttons, "shell-back", BackGlyph, "Back (Esc, the pad's B, the mouse's back button)", () => Back());
            CloseButton = Button(Buttons, closeName, CloseGlyph, "Close and play on", () => Close());
            Crumbs(0);
        }

        private static Button Button(VisualElement parent, string name, string text, string tip, Action click)
        {
            var b = new Button(click) { name = name, text = text, tooltip = tip, focusable = false };
            b.AddToClassList("shell-btn");
            parent.Add(b);
            return b;
        }

        /// <summary>The crumbs: the home crumb first, then the levels of the page; null ends the list. The first
        /// <paramref name="links"/> crumbs take a click (the rest name the level the page itself is). The home crumb
        /// wears the project's name, stylized: the long form ("FFX|Unity") alone on the root page, the short form
        /// ("FFX|U") wherever another crumb follows it.</summary>
        internal void Crumbs(int links, string? level1 = null, string? level2 = null, string? level3 = null)
        {
            int levels = level1 == null ? 0 : level2 == null ? 1 : level3 == null ? 2 : 3;
            int n = levels + 1; // the home crumb plus the levels
            Ui.Text(_crumbs[0], levels > 0 ? HomeShort : HomeLong);
            if (levels > 0) Ui.Text(_crumbs[1], level1!);
            if (levels > 1) Ui.Text(_crumbs[2], level2!);
            if (levels > 2) Ui.Text(_crumbs[3], level3!);
            if (n == _count && links == _links) return;
            _count = n; _links = links;
            for (int i = 0; i < MaxCrumbs; i++)
            {
                bool on = i < n;
                Ui.Show(_crumbs[i], on);
                if (i > 0) Ui.Show(_seps[i - 1], on);
                _crumbs[i].EnableInClassList("shell-crumb-link", on && i < links);
                _crumbs[i].EnableInClassList("shell-crumb-current", on && i == n - 1 && n > 1);
            }
        }

        /// <summary>Back is shown where there is a page to go back to (not at the top page).</summary>
        internal void ShowBack(bool show) => Ui.Show(BackButton, show);

        internal int CrumbCount => _count;
        internal int LinkCount => _links;
        internal Label Crumb(int i) => _crumbs[i];
        /// <summary>The crumbs as text ("FFX|U › Settings"), for the checks (allocates).</summary>
        internal string Text
        {
            get
            {
                var sb = new StringBuilder();
                for (int i = 0; i < _count; i++) { if (i > 0) sb.Append(" › "); sb.Append(_crumbs[i].text); }
                return sb.ToString();
            }
        }
        /// <summary>Tests: a click on crumb <paramref name="index"/> (false where it is not a link).</summary>
        internal bool ClickCrumbForTest(int index)
        {
            if (index >= _links) return false;
            CrumbClicked(index);
            return true;
        }
    }

    /// <summary>
    /// Lane B453: the shell's layout checks (the self-check logs them; a "FAULT" fails it), and the class check for the
    /// owner's poking corner: a child with a background along a rounded panel's bottom must round its own corners to
    /// the panel's (inner) radius, or its square corner shows over the panel's curve.
    /// </summary>
    internal static class ShellChecks
    {
        /// <summary>The children of <paramref name="panel"/> (to <paramref name="depth"/> levels) whose painted corner
        /// pokes past one of the panel's rounded bottom corners, as "name@corner" (empty: none).</summary>
        internal static string CornerFaults(VisualElement panel, int depth = 3)
        {
            var sb = new StringBuilder();
            var box = panel.worldBound;
            var ps = panel.resolvedStyle;
            if (float.IsNaN(box.width) || box.width <= 0) return "";
            Walk(panel, depth, e =>
            {
                var st = e.resolvedStyle;
                if (st.backgroundColor.a < 0.05f || st.display == DisplayStyle.None) return;
                var r = e.worldBound;
                if (r.width <= 0 || r.height <= 0 || r.yMax < box.yMax - ps.borderBottomWidth - 1.5f) return;
                // the inner radius a child flush with the corner needs (the panel's radius less its border)
                float needRight = Mathf.Max(0, ps.borderBottomRightRadius - Mathf.Max(ps.borderRightWidth, ps.borderBottomWidth));
                float needLeft = Mathf.Max(0, ps.borderBottomLeftRadius - Mathf.Max(ps.borderLeftWidth, ps.borderBottomWidth));
                if (needRight > 1 && r.xMax >= box.xMax - ps.borderRightWidth - 1.5f && st.borderBottomRightRadius < needRight - 1)
                    sb.Append(Name(e)).Append("@bottom-right ");
                if (needLeft > 1 && r.xMin <= box.xMin + ps.borderLeftWidth + 1.5f && st.borderBottomLeftRadius < needLeft - 1)
                    sb.Append(Name(e)).Append("@bottom-left ");
            });
            return sb.ToString().TrimEnd();
        }

        private static void Walk(VisualElement e, int depth, Action<VisualElement> visit)
        {
            if (depth <= 0) return;
            foreach (var child in e.Children())
            {
                visit(child);
                Walk(child, depth - 1, visit);
            }
        }

        private static string Name(VisualElement e) =>
            !string.IsNullOrEmpty(e.name) ? e.name : e.GetType().Name;

        private static bool Inside(Rect inner, Rect outer, float slack = 1f) =>
            inner.xMin >= outer.xMin - slack && inner.xMax <= outer.xMax + slack
            && inner.yMin >= outer.yMin - slack && inner.yMax <= outer.yMax + slack;

        private static bool Overlap(Rect a, Rect b) =>
            a.xMin < b.xMax - 0.5f && b.xMin < a.xMax - 0.5f && a.yMin < b.yMax - 0.5f && b.yMin < a.yMax - 0.5f;

        /// <summary>A page with its own panel (Saves, Rename characters) as laid out now, one line: the same checks as
        /// the Esc menu's box, on that panel (allocates; the self-check reads it).</summary>
        internal static string PageReport(VisualElement panel, ShellHeader shell, KeyBadgeRow keys)
        {
            var b = panel.worldBound;
            var sb = new StringBuilder("panel ").Append(Mathf.RoundToInt(b.width)).Append('x').Append(Mathf.RoundToInt(b.height));
            sb.Append(" | crumbs '").Append(shell.Text).Append("' links ").Append(shell.LinkCount);
            var buttons = shell.Buttons.worldBound;
            if (!Inside(buttons, b)) sb.Append(" FAULT buttons outside the panel");
            if (shell.CloseButton.worldBound.width < 8) sb.Append(" FAULT no close button");
            if (shell.CrumbRow.resolvedStyle.display != DisplayStyle.None && Overlap(shell.CrumbRow.worldBound, buttons))
                sb.Append(" FAULT crumbs under the buttons");
            sb.Append(" | keys '").Append(keys.Text).Append('\'');
            for (int i = 0; i < keys.Count; i++)
                if (!Inside(keys.Item(i).worldBound, b)) { sb.Append(" FAULT key ").Append(i).Append(" outside the panel"); break; }
            string corners = CornerFaults(panel);
            if (corners.Length != 0) sb.Append(" FAULT corner ").Append(corners);
            return sb.ToString();
        }

        /// <summary>The Esc menu's shell as laid out now, one line (allocates; the self-check and the tests read it).
        /// </summary>
        internal static string Report(VisualElement box, VisualElement rail, Label title, ShellHeader shell,
            KeyBadgeRow keys, VisualElement footer, VisualElement goTo, bool gotoShown, string screen)
        {
            var sb = new StringBuilder("screen ").Append(screen);
            if (screen == "Saves" || screen == "Rename" || screen.Length == 0) return sb.Append(" (not the box)").ToString();
            var b = box.worldBound;
            sb.Append(" box ").Append(Mathf.RoundToInt(b.width)).Append('x').Append(Mathf.RoundToInt(b.height));
            sb.Append(" | crumbs '").Append(shell.Text).Append("' links ").Append(shell.LinkCount);
            var buttons = shell.Buttons.worldBound;
            if (!Inside(buttons, b)) sb.Append(" FAULT buttons outside the box");
            if (shell.CloseButton.worldBound.width < 8) sb.Append(" FAULT no close button");
            if (Overlap(shell.CrumbRow.worldBound, buttons)) sb.Append(" FAULT crumbs under the buttons");
            if (!Inside(shell.CrumbRow.worldBound, rail.worldBound, 2)) sb.Append(" FAULT crumbs outside the rail");
            if (title.resolvedStyle.display != DisplayStyle.None && Overlap(title.worldBound, buttons))
                sb.Append(" FAULT title under the buttons");
            var f = footer.worldBound;
            sb.Append(" | keys '").Append(keys.Text).Append('\'');
            if (!Inside(f, b)) sb.Append(" FAULT footer outside the box");
            for (int i = 0; i < keys.Count; i++)
                if (!Inside(keys.Item(i).worldBound, f)) { sb.Append(" FAULT key ").Append(i).Append(" outside the footer"); break; }
            string corners = CornerFaults(box);
            if (corners.Length != 0) sb.Append(" FAULT corner ").Append(corners);
            sb.Append(" | goto ").Append(gotoShown ? "shown" : "hidden");
            if (gotoShown && !Inside(goTo.worldBound, rail.worldBound, 2)) sb.Append(" FAULT goto outside the rail");
            return sb.ToString();
        }
    }
}
