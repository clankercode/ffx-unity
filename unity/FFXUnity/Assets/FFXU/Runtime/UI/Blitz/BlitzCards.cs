// FFXU (lane B180, blitz-ui-3): the holder's techniques beside the play menu, and the team menus' player cards.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Blitz
{
    /// <summary>
    /// Two read-only cards drawn from the game's own blitzball data (<see cref="BlitzState"/>, read natively once per
    /// game update; nothing here writes game state or takes input):
    /// <list type="bullet">
    /// <item>In a match, while the game shows our holder's Action Commands or its technique pick: every technique he
    /// has equipped, shot or pass, with its HP cost as the game charges it (the technique's own plus the plain pass or
    /// shot's), greyed where the game leaves it off its list (not enough HP, or too many opponents in the way). The
    /// game lists only the ones it offers, so a holder short of HP saw no techniques at all (the owner, 2026-12-09
    /// 19:02).</item>
    /// <item>In the team menus (<c>bltz0200</c>): on Set Mark, the player under the game's cursor (the pointer moves
    /// it there) with all his stats; on "Mark:", the marker's stats against each opponent's, EN and AT first (the
    /// owner, 2026-12-09 19:07).</item>
    /// </list>
    /// </summary>
    /// <summary>Lane B384 (API 21): one row in a mod-provided section of a blitzball card.</summary>
    public readonly struct BlitzCardRow
    {
        public readonly string Label;
        public readonly string Value;
        public readonly bool Highlight;

        public BlitzCardRow(string label, string value, bool highlight)
        {
            Label = label ?? "";
            Value = value ?? "";
            Highlight = highlight;
        }
    }

    /// <summary>Lane B384 (API 21): a mod-provided section rendered inside (or as) the half-time intermission card.</summary>
    public sealed class BlitzCardSection
    {
        public string ModId = "";
        public string SectionId = "";
        public string Title = "";
        public string EmptyText = "";
        public bool Standalone;
        public readonly List<BlitzCardRow> Rows = new List<BlitzCardRow>();
    }

    internal sealed class BlitzCards
    {
        /// <summary>bltz0200's messages: Set Mark (our six and Done), "Mark:" (their six and No Mark), and Set Techs grids.</summary>
        internal const int SetMarkMessage = 37, MarkMessage = 39, TechGridMessage = 33, TechGridNextMessage = 34;
        internal const int Positions = 6;
        private static readonly string[] PositionNames = { "LF", "RF", "MF", "LD", "RD", "GL" };

        private readonly VisualElement _parent, _tech, _setup, _modRoot;
        private readonly Label _techHead, _setupHead;
        private readonly List<Line> _techLines = new(), _setupLines = new();
        private readonly List<BlitzCardSection> _modSections = new();
        private int _modSectionsVersion, _renderedModVersion = -1;
        private bool _renderedModHadNative;
        private Vector2 _size;
        private int _techKey = int.MinValue, _setupKey = int.MinValue;
        private bool _techShown, _setupShown, _setupMark, _setupHasNative, _setupStandalone, _classic;
        private bool _lastSetUp, _lastHalfTime, _lastGridOpen, _lastBlocked;

        private sealed class Line
        {
            internal readonly VisualElement Row;
            internal readonly Label Name, Value;
            internal Line(VisualElement parent)
            {
                Row = new VisualElement { pickingMode = PickingMode.Ignore };
                Row.AddToClassList("blitz-card-row");
                parent.Add(Row);
                Name = Ui.Label(Row, "blitz-card-name");
                Name.enableRichText = true;
                Value = Ui.Label(Row, "blitz-card-value");
                Value.enableRichText = true;
            }
        }

        internal BlitzCards(VisualElement parent)
        {
            _parent = parent;
            _tech = Card("blitz-techs", out _techHead);
            _setup = Card("blitz-setup", out _setupHead);
            _modRoot = new VisualElement { name = "blitz-setup-mod-sections", pickingMode = PickingMode.Ignore };
            Ui.Show(_modRoot, false);
            _setup.Add(_modRoot);
            _parent.RegisterCallback<GeometryChangedEvent>(e => Place(e.newRect.size));
            _setup.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (Mathf.Abs(e.newRect.width - e.oldRect.width) > 0.5f || Mathf.Abs(e.newRect.height - e.oldRect.height) > 0.5f)
                    PlaceSetup();
            });
        }

        private VisualElement Card(string name, out Label head)
        {
            var card = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            card.AddToClassList("blitz-card");
            _parent.Add(card);
            head = Ui.Label(card, "blitz-card-head");
            head.enableRichText = true;
            Ui.Show(card, false);
            return card;
        }

        /// <summary>For the checks.</summary>
        internal bool TechsShown => _techShown;
        internal bool SetupShown => _setupShown;
        internal VisualElement TechBox => _tech;
        internal VisualElement SetupBox => _setup;
        internal string TechText => Dump(_techHead, _techLines, null);
        internal string SetupText => Dump(_setupHead, _setupLines, _modRoot);
        internal int ModSectionCount => _modSections.Count;

        /// <summary>Lane B384 (API 21): registers or updates a mod-provided section on the half-time intermission card.</summary>
        internal void SetModSection(string modId, string sectionId, string title, string emptyText, bool standalone,
            IReadOnlyList<BlitzCardRow> rows)
        {
            BlitzCardSection? existing = null;
            for (int i = 0; i < _modSections.Count; i++)
            {
                if (string.Equals(_modSections[i].ModId, modId, StringComparison.Ordinal)
                    && string.Equals(_modSections[i].SectionId, sectionId, StringComparison.Ordinal))
                {
                    existing = _modSections[i];
                    break;
                }
            }
            if (existing == null)
            {
                existing = new BlitzCardSection { ModId = modId, SectionId = sectionId };
                _modSections.Add(existing);
            }
            existing.Title = title ?? "";
            existing.EmptyText = emptyText ?? "";
            existing.Standalone = standalone;
            existing.Rows.Clear();
            if (rows != null)
                for (int i = 0; i < rows.Count; i++) existing.Rows.Add(rows[i]);
            _modSectionsVersion++;
        }

        /// <summary>Lane B384 (API 21): removes one section (or all sections for <paramref name="modId"/> when null).</summary>
        internal bool ClearModSection(string modId, string? sectionId)
        {
            bool removed = false;
            for (int i = _modSections.Count - 1; i >= 0; i--)
            {
                if (!string.Equals(_modSections[i].ModId, modId, StringComparison.Ordinal)) continue;
                if (sectionId != null && !string.Equals(_modSections[i].SectionId, sectionId, StringComparison.Ordinal)) continue;
                _modSections.RemoveAt(i);
                removed = true;
            }
            if (removed) _modSectionsVersion++;
            return removed;
        }

        private static string Dump(Label head, List<Line> lines, VisualElement? modRoot)
        {
            var b = new StringBuilder(head.style.display != DisplayStyle.None ? head.text : "");
            foreach (var l in lines)
                if (l.Row.style.display != DisplayStyle.None)
                {
                    if (b.Length > 0) b.Append('\n');
                    b.Append(MessageView.Clean(l.Name.text)).Append(" | ").Append(MessageView.Clean(l.Value.text))
                        .Append(l.Row.ClassListContains("blitz-card-off") ? " (off)" : "")
                        .Append(l.Row.ClassListContains("blitz-card-on") ? " (cursor)" : "");
                }
            if (modRoot != null && modRoot.style.display != DisplayStyle.None)
            {
                for (int i = 0; i < modRoot.childCount; i++)
                {
                    var child = modRoot[i];
                    if (child.style.display == DisplayStyle.None) continue;
                    if (child is Label lbl)
                    {
                        if (b.Length > 0) b.Append('\n');
                        b.Append(MessageView.Clean(lbl.text));
                    }
                    else if (child.childCount >= 2 && child[0] is Label lName && child[1] is Label lVal)
                    {
                        if (b.Length > 0) b.Append('\n');
                        b.Append(MessageView.Clean(lName.text)).Append(" | ").Append(MessageView.Clean(lVal.text))
                            .Append(child.ClassListContains("blitz-card-on") ? " (ours)" : "");
                    }
                }
            }
            return b.ToString();
        }

        /// <summary>
        /// Where the set-up card sits in the panel. The game's own set-up lists (the Positions/formation list) are
        /// drawn in the frame's top band, so the card must stay out of that band:
        /// <list type="bullet">
        /// <item>Set Mark (msg 37) by its top-left corner in the empty right half: that page's list is in the left
        /// column (lane B299).</item>
        /// <item>"Mark:" (msg 39), the Tech Copy comparison, by its bottom-right corner at the bottom right of the
        /// game's frame (lane B299, the owner 2026-12-13 22:25: "in the bottom right quadrant so it doesn't overlap
        /// anything important"), so it grows up and left at any Interface scale and stays clear of the player list
        /// (top left), the "Mark:" window (top right) and the help text (bottom middle).</item>
        /// <item>A mod-only card (a mod section with no native card, the half-time Assign Positions page) below the
        /// game's Positions list, in the right column of the frame: on that page the list is in the right column of
        /// the frame's top band (the owner, 2026-12-15 20:53: "top scorers ... overlaps positions that we're
        /// setting"), and the space under it is the free area (lane B413).</item>
        /// </list>
        /// </summary>
        internal static Vector2 SetupOrigin(Vector2 panelSize, bool markMode, bool standalone = false)
        {
            var frame = MessageView.DesignFrame(panelSize);
            if (markMode)
                return new Vector2(frame.xMax - frame.width * MarkInset, frame.yMax - frame.height * MarkInset);
            if (standalone)
                return new Vector2(frame.x + frame.width * 0.60f, frame.y + frame.height * StandaloneTop);
            return new Vector2(frame.x + frame.width * 0.60f, frame.y + frame.height * 0.28f);
        }

        /// <summary>The "Mark:" card's inset from the frame's bottom-right corner, a share of the frame.</summary>
        internal const float MarkInset = 0.025f;
        /// <summary>Minimum viewport padding (panel units) so mod sections never push the set-up card off screen.</summary>
        internal const float ViewportInset = 8f;
        /// <summary>The game's Positions list, in the frame: its top and bottom (the "Positions" title and the six rows).</summary>
        internal const float PositionsBandTop = 0.12f, PositionsBandBottom = 0.42f;
        /// <summary>Where a mod-only card starts: just under the game's Positions list.</summary>
        internal const float StandaloneTop = 0.44f;

        /// <summary>
        /// The band of the game's frame where its own Positions/formation list is drawn on the Assign Positions page:
        /// the "Positions" title and the LF..KP rows, in the right column of the frame's top half (measured on the
        /// owner's set-up screenshot, 2026-12-15 20:53, and the reference stills of Assign Positions). The set-up
        /// card must never cover it, whatever a mod adds to the card (lane B413).
        /// </summary>
        internal static Rect GamePositionsBand(Vector2 panelSize)
        {
            var frame = MessageView.DesignFrame(panelSize);
            return new Rect(frame.x + frame.width * 0.60f, frame.y + frame.height * PositionsBandTop,
                frame.width * 0.12f, frame.height * (PositionsBandBottom - PositionsBandTop));
        }

        /// <summary>
        /// The same list on the Set Mark page, where the game draws it in the left column instead (the labels and the
        /// names of the players under the cursor).
        /// </summary>
        internal static Rect GameSetMarkBand(Vector2 panelSize)
        {
            var frame = MessageView.DesignFrame(panelSize);
            return new Rect(frame.x + frame.width * 0.08f, frame.y + frame.height * 0.12f,
                frame.width * 0.22f, frame.height * 0.38f);
        }

        /// <summary>
        /// The height a mod-only card may have: the free area under the game's Positions list, in panel units. A
        /// section taller than this is cut off rather than reaching the list (lane B413).
        /// </summary>
        internal static float StandaloneFreeHeight(Vector2 panelSize)
        {
            var frame = MessageView.DesignFrame(panelSize);
            return Mathf.Max(0f, frame.height * (1f - StandaloneTop) - ViewportInset);
        }

        /// <summary>
        /// The set-up card's box for a card of <paramref name="cardSize"/> (panel units): Set Mark's top-left corner at
        /// its point, "Mark:"'s bottom-right corner at its point, a mod-only card's top-left corner at the free area
        /// under the game's Positions list (<see cref="SetupOrigin"/>), clamped inside <paramref name="panelSize"/> so
        /// mod sections never push the card off screen at any aspect ratio or UI scale.
        /// </summary>
        internal static Rect SetupRect(Vector2 panelSize, bool markMode, Vector2 cardSize, bool standalone = false)
        {
            var at = SetupOrigin(panelSize, markMode, standalone);
            float maxW = Mathf.Max(0f, panelSize.x - 2f * ViewportInset);
            float maxH = Mathf.Max(0f, panelSize.y - 2f * ViewportInset);
            float w = Mathf.Min(cardSize.x, maxW);
            float h = Mathf.Min(cardSize.y, maxH);
            if (standalone) h = Mathf.Min(h, StandaloneFreeHeight(panelSize));
            float x = markMode ? at.x - w : at.x;
            float y = markMode ? at.y - h : at.y;
            float maxX = Mathf.Max(ViewportInset, panelSize.x - ViewportInset - w);
            float maxY = Mathf.Max(ViewportInset, panelSize.y - ViewportInset - h);
            return new Rect(Mathf.Clamp(x, ViewportInset, maxX), Mathf.Clamp(y, ViewportInset, maxY), w, h);
        }

        internal void Place(Vector2 size)
        {
            if (!(size.x > 0f) || !(size.y > 0f)) return;
            _size = size;
            var frame = MessageView.DesignFrame(size);
            // beside the game's play menu (top left of its frame) and clear of the radar on the right
            _tech.style.left = frame.x + frame.width * 0.035f;
            _tech.style.top = frame.y + frame.height * 0.30f;
            PlaceSetup();
        }

        private void PlaceSetup()
        {
            if (!(_size.x > 0f) || !(_size.y > 0f)) return;
            // a mod-only card never grows into the game's Positions list: the free area under it caps its height,
            // and the card clips what does not fit instead of painting over the list
            _setup.style.overflow = _setupStandalone ? Overflow.Hidden : Overflow.Visible;
            _setup.style.maxHeight = _setupStandalone
                ? StandaloneFreeHeight(_size)
                : Mathf.Max(0f, _size.y - 2f * ViewportInset);
            var cardSize = _setup.layout.size;
            bool laidOut = !float.IsNaN(cardSize.x) && !float.IsNaN(cardSize.y) && cardSize.x > 1f && cardSize.y > 1f;
            if (laidOut)
            {
                var r = SetupRect(_size, _setupMark, cardSize, _setupStandalone);
                if (_setupMark)
                {
                    // by its bottom-right corner: the card's own size (it grows with the Interface scale) never pushes
                    // it out of the quadrant or off the frame
                    _setup.style.left = StyleKeyword.Auto; _setup.style.top = StyleKeyword.Auto;
                    _setup.style.right = _size.x - r.xMax; _setup.style.bottom = _size.y - r.yMax;
                }
                else
                {
                    _setup.style.right = StyleKeyword.Auto; _setup.style.bottom = StyleKeyword.Auto;
                    _setup.style.left = r.x; _setup.style.top = r.y;
                }
                return;
            }
            var at = SetupOrigin(_size, _setupMark, _setupStandalone);
            if (_setupMark)
            {
                _setup.style.left = StyleKeyword.Auto; _setup.style.top = StyleKeyword.Auto;
                _setup.style.right = _size.x - at.x; _setup.style.bottom = _size.y - at.y;
            }
            else
            {
                _setup.style.right = StyleKeyword.Auto; _setup.style.bottom = StyleKeyword.Auto;
                _setup.style.left = at.x; _setup.style.top = at.y;
            }
        }

        /// <summary>Tests: the set-up card shows "Mark:" (placed by its bottom-right corner) or Set Mark.</summary>
        internal void SetMarkModeForTest(bool markMode) { _setupMark = markMode; PlaceSetup(); }

        /// <summary>Tests: the set-up card is a mod's own (no native card), so it sits under the game's Positions list.</summary>
        internal void SetStandaloneForTest(bool standalone) { _setupStandalone = standalone; PlaceSetup(); }

        /// <summary>Whether the set-up card is placed as a mod section alone (no native player card); true while it is
        /// hidden too, as its styles are (it says how the card is placed, like the "Mark:" mode).</summary>
        internal bool SetupStandalone => _setupStandalone;

        /// <summary>
        /// Tests: the game is on a half-time set-up screen where the mod sections stand alone (no native player
        /// card), as <see cref="Render"/> finds it once per new game update.
        /// </summary>
        internal void RenderModOnlyForTest()
        {
            _lastSetUp = true; _lastHalfTime = true; _lastGridOpen = false; _lastBlocked = false;
            _setupHasNative = false;
            RefreshModSections();
        }

        /// <summary>
        /// Tests: the game shows Set Mark or "Mark:" with the cursor on one of our players, as <see cref="Render"/>
        /// finds it once per new game update. <paramref name="state"/> needs no names read (<c>#id</c> is shown).
        /// </summary>
        internal void RenderNativeForTest(BlitzState state, bool markMode, int cursor)
        {
            _lastSetUp = true; _lastHalfTime = true; _lastGridOpen = false; _lastBlocked = false;
            _setupHasNative = true;
            Ui.Show(_setupHead, true);
            RenderSetup(state, null, markMode ? MarkMessage : SetMarkMessage, cursor);
            RefreshModSections();
        }

        /// <summary>Hides both (no match or team menu, a menu over the game, a battle).</summary>
        internal void Hide()
        {
            if (_techShown) { _techShown = false; Ui.Show(_tech, false); _techKey = int.MinValue; }
            if (_setupShown) { _setupShown = false; _setupHasNative = false; Ui.Show(_setup, false); _setupKey = int.MinValue; }
            // _setupMark and _setupStandalone stay as the card's styles are (both say how the card is placed): the
            // next show sees the mode it needs against them and places the card again when it differs. Reset
            // _setupStandalone here and a native card shown straight after a mod-only one kept the mod-only card's
            // clip and place (lane B413 review).
            _lastSetUp = false; _lastHalfTime = false; _lastGridOpen = false;
        }

        /// <summary>Per drawn frame: hides while a menu covers the game, syncs Classic look (F7), and reflects live mod section edits.</summary>
        internal void Cover(bool blocked)
        {
            _lastBlocked = blocked;
            if (blocked) Hide();
            else if (_lastSetUp && _renderedModVersion != _modSectionsVersion) RefreshModSections();
            SyncLook();
        }

        private void SyncLook()
        {
            bool classic = Looks.LiveLook.Classic;
            if (classic == _classic) return;
            _classic = classic;
            _tech.EnableInClassList("blitz-card-classic", classic);
            _setup.EnableInClassList("blitz-card-classic", classic);
        }

        /// <summary>Once per new game update, after the radar has read <paramref name="state"/>.</summary>
        internal void Render(BlitzState state, Snapshot s, UiText text, bool blocked) =>
            Render(state, null, s, text, blocked);

        /// <summary>Once per new game update, after the radar has read <paramref name="state"/> and <paramref name="scorers"/>.</summary>
        internal void Render(BlitzState state, BlitzScorers? scorers, Snapshot s, UiText text, bool blocked)
        {
            SyncLook();
            _lastBlocked = blocked;
            if (blocked || s.World.Battle || text.Game == null) { Hide(); return; }
            if (_size == Vector2.zero) Place(_parent.layout.size);
            bool techs = TechCardWanted(state);
            if (techs) RenderTechs(state, text);
            else if (_techShown) { _techShown = false; Ui.Show(_tech, false); _techKey = int.MinValue; }
            int window = -1, message = -1;
            bool gridOpen = false;
            if (state.SetUp)
                for (int w = 0; w < BlitzState.Windows; w++)
                {
                    int m = state.MessageIn(w);
                    if (m == TechGridMessage || m == TechGridNextMessage) gridOpen = true;
                    if (window < 0 && (m == SetMarkMessage || m == MarkMessage)) { window = w; message = m; }
                }
            _lastSetUp = state.SetUp;
            _lastHalfTime = scorers != null && scorers.Active && scorers.HalfTime;
            _lastGridOpen = gridOpen;
            int cursor = window >= 0 ? CursorOf(s, window) : -1;
            if (window >= 0 && cursor >= 0 && cursor < Positions)
            {
                _setupHasNative = true;
                Ui.Show(_setupHead, true);
                RenderSetup(state, text, message, cursor);
                RefreshModSections();
            }
            else
            {
                _setupHasNative = false;
                _setupKey = int.MinValue;
                RefreshModSections();
            }
        }

        private bool HasStandaloneModSection()
        {
            for (int i = 0; i < _modSections.Count; i++)
                if (_modSections[i].Standalone) return true;
            return false;
        }

        private void RefreshModSections()
        {
            bool allowStandalone = _lastSetUp && _lastHalfTime && !_lastGridOpen && !_lastBlocked && HasStandaloneModSection();
            bool showMod = _setupHasNative ? _modSections.Count > 0 : allowStandalone;
            // a mod-only card (no native player card) goes below the game's Positions list, in the right column of
            // the frame's top band (lane B413)
            bool standalone = !_setupHasNative && showMod;
            if (standalone != _setupStandalone)
            {
                _setupStandalone = standalone;
                PlaceSetup();
            }
            if (!_setupHasNative && !showMod)
            {
                if (_setupShown) { _setupShown = false; Ui.Show(_setup, false); }
                Ui.Show(_modRoot, false);
                _renderedModVersion = _modSectionsVersion;
                _renderedModHadNative = false;
                return;
            }
            if (!_setupHasNative)
            {
                if (_setupMark) { _setupMark = false; PlaceSetup(); }
                Ui.Show(_setupHead, false);
                for (int i = 0; i < _setupLines.Count; i++) Ui.Show(_setupLines[i].Row, false);
                if (!_setupShown) { _setupShown = true; Ui.Show(_setup, true); }
            }
            if (!showMod)
            {
                Ui.Show(_modRoot, false);
                _renderedModVersion = _modSectionsVersion;
                _renderedModHadNative = _setupHasNative;
                return;
            }
            if (_renderedModVersion != _modSectionsVersion || _renderedModHadNative != _setupHasNative)
            {
                _renderedModVersion = _modSectionsVersion;
                _renderedModHadNative = _setupHasNative;
                _modRoot.Clear();
                bool first = !_setupHasNative;
                for (int si = 0; si < _modSections.Count; si++)
                {
                    var sec = _modSections[si];
                    if (!_setupHasNative && !sec.Standalone) continue;
                    if (!first)
                    {
                        var sep = new VisualElement { pickingMode = PickingMode.Ignore };
                        sep.AddToClassList("blitz-card-sep");
                        _modRoot.Add(sep);
                    }
                    first = false;
                    if (sec.Title.Length > 0)
                    {
                        var head = Ui.Label(_modRoot, _setupHasNative ? "blitz-card-subhead" : "blitz-card-head");
                        head.enableRichText = false;
                        head.text = sec.Title;
                    }
                    if (sec.Rows.Count == 0 && sec.EmptyText.Length > 0)
                    {
                        var empty = Ui.Label(_modRoot, "blitz-card-empty");
                        empty.enableRichText = false;
                        empty.text = sec.EmptyText;
                    }
                    else
                    {
                        for (int ri = 0; ri < sec.Rows.Count; ri++)
                        {
                            var r = sec.Rows[ri];
                            var line = new Line(_modRoot);
                            line.Row.AddToClassList("blitz-card-mod-row");
                            line.Name.enableRichText = false;
                            line.Value.enableRichText = false;
                            Set(line, r.Label, r.Value, false, r.Highlight);
                        }
                    }
                }
            }
            if (_modRoot.childCount > 0) UiOrder.Forward(_modRoot); // mod rows stay above the card's own rows
            Ui.Show(_modRoot, _modRoot.childCount > 0);
        }

        /// <summary>The card shows while the game offers our holder its Action Commands or its techniques.</summary>
        internal static bool TechCardWanted(BlitzState state) =>
            state.Active && !state.Tutorial && state.ActionMenu && state.HolderIsOurs;

        private static int CursorOf(Snapshot s, int window)
        {
            foreach (var m in s.Messages)
                if (m.Window == window && m.State == 2) return m.Choice;
            return -1;
        }

        internal void RenderTechs(BlitzState state, UiText? text)
        {
            int key = state.HolderHp * 31 + state.Holder;
            for (int i = 0; i < state.TechCount; i++) key = key * 17 + state.TechId[i] * 7 + state.TechFlags[i] + state.TechCost[i];
            key = key * 13 + state.Barred;
            if (key != _techKey)
            {
                _techKey = key;
                Ui.Text(_techHead, "Techniques  <color=#ffe085>" + Num(state.HolderHp) + " HP</color>");
                int n = 0;
                for (int i = 0; i < state.TechCount; i++)
                {
                    byte flags = state.TechFlags[i];
                    if ((flags & (BlitzState.TechShoot | BlitzState.TechPass)) == 0) continue;
                    var line = LineAt(_tech, _techLines, n++);
                    string kind = (flags & BlitzState.TechShoot) != 0 ? "Shoot" : "Pass";
                    string name = Name(text, FfxGame.BlitzTechs, state.TechId[i]);
                    bool on = (flags & BlitzState.TechAffordable) != 0;
                    string tag = " <size=80%><color=#9fc3c8>" + kind + "</color></size>";
                    Set(line, name + tag, Num(state.TechCost[i]) + " HP", !on, false);
                }
                if (n == 0)
                {
                    var none = LineAt(_tech, _techLines, n++);
                    Set(none, "<i>None equipped</i>", "", false, false);
                }
                for (int i = n; i < _techLines.Count; i++) Ui.Show(_techLines[i].Row, false);
            }
            if (!_techShown) { _techShown = true; Ui.Show(_tech, true); }
        }

        private void RenderSetup(BlitzState state, UiText? text, int message, int cursor)
        {
            bool markMode = message == MarkMessage;
            if (markMode != _setupMark) { _setupMark = markMode; PlaceSetup(); }
            int marker = state.Marker < Positions ? state.Marker : -1;
            int key = message * 1000 + cursor * 10 + (marker + 1);
            for (int i = 0; i < state.Setup.Length; i++) key = key * 7 + state.Setup[i];
            for (int i = 0; i < BlitzState.Slots; i++) key = key * 5 + state.Player[i];
            if (key != _setupKey)
            {
                _setupKey = key;
                if (message == SetMarkMessage) Stats(state, text, cursor);
                else Compare(state, text, marker, cursor);
            }
            if (!_setupShown) { _setupShown = true; Ui.Show(_setup, true); }
        }

        /// <summary>Set Mark: the player under the cursor (slot <paramref name="slot"/>, our team) with all his stats.</summary>
        private void Stats(BlitzState state, UiText? text, int slot)
        {
            Ui.Text(_setupHead, PositionNames[slot] + "  " + Name(text, FfxGame.BlitzPlayers, state.Player[slot]));
            int n = 0;
            for (int k = 0; k < BlitzState.SetupStats; k += 2)
            {
                var a = (BlitzState.SetupStat)k;
                var b = (BlitzState.SetupStat)(k + 1);
                var line = LineAt(_setup, _setupLines, n++);
                Set(line, StatPair(a, state.SetupOf(a, slot)), StatPair(b, state.SetupOf(b, slot)), false, false);
            }
            for (int i = n; i < _setupLines.Count; i++) Ui.Show(_setupLines[i].Row, false);
        }

        /// <summary>
        /// "Mark:": the marker's stats against each opponent's. A tackle is the marker's AT against the holder's EN, and
        /// the opponent's AT against the marker's EN when he has the ball (the game's own break-through check), so
        /// each line shows the opponent's EN and AT and the marker's edge in each (green ahead, red behind).
        /// </summary>
        private void Compare(BlitzState state, UiText? text, int marker, int cursor)
        {
            int en = marker >= 0 ? state.SetupOf(BlitzState.SetupStat.EN, marker) : 0;
            int at = marker >= 0 ? state.SetupOf(BlitzState.SetupStat.AT, marker) : 0;
            string who = marker >= 0 ? Name(text, FfxGame.BlitzPlayers, state.Player[marker]) : "Marker";
            Ui.Text(_setupHead, who + "  <color=#9fc3c8>EN</color> " + Num(en) + "  <color=#9fc3c8>AT</color> " + Num(at));
            int n = 0;
            for (int r = 0; r < Positions; r++)
            {
                int slot = BlitzState.TeamSize + r;
                int theirEn = state.SetupOf(BlitzState.SetupStat.EN, slot);
                int theirAt = state.SetupOf(BlitzState.SetupStat.AT, slot);
                var line = LineAt(_setup, _setupLines, n++);
                string name = PositionNames[r] + " " + Name(text, FfxGame.BlitzPlayers, state.Player[slot]);
                string value = marker >= 0
                    ? "EN " + Num(theirEn) + Edge(at - theirEn) + "  AT " + Num(theirAt) + Edge(en - theirAt)
                    : "EN " + Num(theirEn) + "  AT " + Num(theirAt);
                Set(line, name, value, false, r == cursor);
            }
            for (int i = n; i < _setupLines.Count; i++) Ui.Show(_setupLines[i].Row, false);
        }

        /// <summary>The marker's edge: his stat minus the opponent's, green ahead, red behind.</summary>
        internal static string Edge(int d) =>
            d > 0 ? " <color=#85e7a6>+" + Num(d) + "</color>"
            : d < 0 ? " <color=#ff7777>" + Num(d) + "</color>"
            : " <color=#b6bdc9>±0</color>";

        private static string StatPair(BlitzState.SetupStat stat, int value) =>
            "<color=#9fc3c8>" + stat + "</color> " + Num(value);

        private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);

        private static Line LineAt(VisualElement card, List<Line> lines, int i)
        {
            while (lines.Count <= i) lines.Add(new Line(card));
            Ui.Show(lines[i].Row, true);
            return lines[i];
        }

        private static void Set(Line line, string name, string value, bool off, bool on)
        {
            Ui.Text(line.Name, name);
            Ui.Text(line.Value, value);
            line.Row.EnableInClassList("blitz-card-off", off);
            line.Row.EnableInClassList("blitz-card-on", on);
        }

        /// <summary>A name from the game's macro dictionary, "#id" when it isn't read yet.</summary>
        private static string Name(UiText? text, int dict, int entry)
        {
            if (entry == 0xff) return "—";
            var bytes = text?.Game?.BlitzName(dict, entry);
            if (bytes == null) return "#" + Num(entry);
            var name = MessageView.Clean(text!.Raw(bytes));
            return name.Length > 0 ? EscapeRich(name) : "#" + Num(entry);
        }

        private static string EscapeRich(string s) => s.IndexOf('<') < 0 ? s : s.Replace("<", "<noparse><</noparse>");
    }
}
