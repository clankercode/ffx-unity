// Reference: gd-ffx godot/src/MessageView.cs (dc64581), MIT OR Apache-2.0.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    public sealed class MessageView
    {
        private static readonly string[] TitleEnglish = { "New Game", "Load" };
        private static readonly string[] TitleJapanese = { "ニューゲーム", "ロード" };
        private readonly Dictionary<int, Window> _windows = new();
        private readonly VisualElement _root;
        private readonly Ui _ui;
        private readonly VisualElement _title;
        private readonly MenuList _titleRows, _titleSettings;
        private VisualElement _party;
        private readonly Func<Rect> _partyRect;
        private readonly Func<Rect> _skipFmvRect;
        private float _lastSubMult = float.NaN, _lastSubPx = float.NaN;
        // Lane B322: the last inputs of SubtitleScaleNow and the pair they gave (NaN / -1: nothing worked out yet)
        private float _nowSetting = float.NaN, _nowPanel = float.NaN, _nowMult, _nowPx;
        private Vector2Int _nowScreen;
        private UiLayout _nowLayout = (UiLayout)(-1);
        private bool _lastSkipFmvVisible;
        private static readonly string[] TitleSettings = { "Settings" };
        internal MenuList Choices { get; private set; }
        internal MenuList TitleChoices => _titleRows;
        internal string Body { get; private set; } = "";
        /// <summary>For the checks: the opacity window <paramref name="id"/> is drawn at (-1 when not drawn).</summary>
        internal float OpacityForTest(int id) =>
            _windows.TryGetValue(id, out var w) && w.Draws ? w.Panel.resolvedStyle.opacity : -1;
        /// <summary>
        /// For the checks (lane B154): each shown bare window's text box in screen pixels (top-left origin).
        /// </summary>
        internal string BareBoxesForTest()
        {
            var b = new System.Text.StringBuilder();
            foreach (var w in _windows.Values)
            {
                if (!w.Shown || !w.Bare) continue;
                var r = w.Body.worldBound;
                var panelScale = w.Root.panel?.visualTree?.worldBound.width is float pw && pw > 0
                    ? Screen.width / pw : 1f;
                b.Append(b.Length > 0 ? ";" : "").Append(w.Id).Append(':')
                    .Append(Mathf.RoundToInt(r.x * panelScale)).Append(',')
                    .Append(Mathf.RoundToInt(r.y * panelScale)).Append(',')
                    .Append(Mathf.RoundToInt(r.width * panelScale)).Append(',')
                    .Append(Mathf.RoundToInt(r.height * panelScale));
            }
            return b.ToString();
        }
        /// <summary>
        /// For the contrast measure (lane B154): hides (or shows again) the text of every bare window while its band
        /// stays,
        /// so a picture shows exactly what lies behind the glyphs.
        /// </summary>
        internal void HideBareTextForTest(bool hide)
        {
            foreach (var w in _windows.Values)
                if (w.Shown && w.Bare)
                {
                    w.Body.style.visibility = hide ? Visibility.Hidden : StyleKeyword.Null;
                    w.Fill.style.visibility = hide ? Visibility.Hidden : StyleKeyword.Null; // lane B200: and its fill
                    w.Keys.style.visibility = hide ? Visibility.Hidden : StyleKeyword.Null; // lane B361: key-hint block
                }
        }
        /// <summary>
        /// For the checks (lane B154): whether a fully opened bare window (no plate) with text is shown.
        /// </summary>
        internal bool BareShownForTest()
        {
            foreach (var w in _windows.Values)
                if (w.Shown && w.Bare && w.State == 2 && w.Panel.resolvedStyle.opacity > 0.99f) return true;
            return false;
        }
        /// <summary>
        /// For the checks: how far the game has opened window <paramref name="id"/> (0..1; -1 unknown).
        /// </summary>
        internal float OpennessForTest(int id) => _windows.TryGetValue(id, out var w) && w.Shown ? w.Openness : -1;
        /// <summary>For the checks: the drawn panel box and viewport size for window <paramref name="id"/>.</summary>
        internal bool BoundsForTest(int id, out Rect panel, out Vector2 view)
        {
            if (_windows.TryGetValue(id, out var w) && w.Shown)
            {
                panel = w.Panel.layout;
                view = w.Root.layout.size;
                return true;
            }
            panel = default; view = default;
            return false;
        }

        internal MessageView(VisualElement root, Ui ui)
        {
            root = Ui.Safe(root); // lane B11: the title menu and the game's message windows map into the safe area
            _root = root;
            _ui = ui;
            _title = Ui.Panel(root, "title-menu", 390);
            // The classic title backdrop contains the old labels baked into its right side.
            _title.style.right = 0;
            _title.style.bottom = Length.Percent(33);
            _title.style.minHeight = 120;
            _title.style.backgroundColor = (Color)new Color32(12, 26, 48, 255);
            _titleRows = ui.Menu(_title, "title-choices");
            // FFXU's Settings on the title (lane B7): the PC menu opened on Settings; Esc and pad View do the same.
            _titleSettings = ui.Menu(_title, "title-settings");
            _titleSettings.Present(TitleSettings, -1,
                local: (_, click) => { if (click) Ui.Instance?.Pause.OpenSettings(); });
            Ui.Show(_title, false);
            _partyRect = PartyRect;
            _skipFmvRect = SkipFmvRect;
            _party = root.Q("battle-party");
            if (_party != null)
                _party.RegisterCallback<GeometryChangedEvent>(_ => PlaceShown());
            // lane B216: the view does not follow the look: bare lines are drawn the same in Classic and Remastered
            // (B154's LiveLook.Changed listener is gone), so F7 has nothing to restyle here
            // lane B154: a resize re-anchors every window (Window.Place on the root's geometry change); the bare lines'
            // separation is redone after those, from the new places, also while the game is held (no window update)
            root.RegisterCallback<GeometryChangedEvent>(_ => root.schedule.Execute(SeparateBare));
        }

        /// <summary>Tests (lane B200): whether the window is drawn in the heavy style, and its fill's text.</summary>
        internal bool HeavyForTest(int id, out string fill)
        {
            fill = _windows.TryGetValue(id, out var w) ? w.Fill.text : null;
            return w != null && w.Heavy && w.Fill.style.display.value == DisplayStyle.Flex;
        }

        /// <summary>
        /// Tests (review of B200): the raw text currently set on the stroke (body) label of window
        /// <paramref name="id"/>.
        /// </summary>
        internal string BodyTextForTest(int id) =>
            _windows.TryGetValue(id, out var w) ? w.Body.text : null;

        /// <summary>
        /// Tests (review of B200): the font definition currently set on the body label of window <paramref name="id"/>.
        /// </summary>
        internal StyleFontDefinition BodyFontForTest(int id) =>
            _windows.TryGetValue(id, out var w)
                ? w.Body.style.unityFontDefinition
                : new StyleFontDefinition(StyleKeyword.Null);

        /// <summary>
        /// Tests (review of B200): whether Body and Fill share the body wrapper and whether it is visible.
        /// </summary>
        internal bool FillWrappedForTest(int id, out bool wrapShown)
        {
            if (!_windows.TryGetValue(id, out var w)) { wrapShown = false; return false; }
            wrapShown = w.BodyWrap.style.display.value != DisplayStyle.None;
            return w.Body.parent == w.BodyWrap && w.Fill.parent == w.BodyWrap && w.BodyWrap.parent == w.Panel;
        }

        /// <summary>Tests: whether the window's soft band is drawn.</summary>
        internal bool BandShownForTest(int id) =>
            _windows.TryGetValue(id, out var w) && w.Band.style.display.value == DisplayStyle.Flex;

        /// <summary>
        /// Lane B403, for the checks: the badges behind the key runs of window <paramref name="id"/> (a text that names
        /// buttons), as last laid out: one group per badge, "<c>line:x,y,w,h</c>": its line from the text's first (0)
        /// and its box in points from the text's top-left corner without its indent (x: the badge's left edge). Null
        /// when the window has none laid out.
        /// </summary>
        internal string KeyRunsForTest(int id) =>
            _windows.TryGetValue(id, out var w) ? w.RunsForTest() : null;

        /// <summary>
        /// Lane B403, for the checks: window <paramref name="id"/>'s body label (its text, measures, place).
        /// </summary>
        internal TextElement BodyLabelForTest(int id) => _windows.TryGetValue(id, out var w) ? w.Body : null;

        /// <summary>Lane B403, for the checks: window <paramref name="id"/>'s plate (its laid-out box).</summary>
        internal VisualElement PlateForTest(int id) => _windows.TryGetValue(id, out var w) ? w.Panel : null;

        /// <summary>
        /// Lane B403, for the checks: the figures a badge is placed from, in points: the body's font size, the
        /// natural line of its font (how far apart its lines lie without a tag; the first line's baseline its share
        /// below the text's top), how far apart the text engine lays its lines (that, or a pitched body's tag's),
        /// how far a pitched body is moved down to centre its lines, its indent, and its badges' height. False when
        /// the window has no runs laid out.
        /// </summary>
        internal bool RunMetricsForTest(int id, out float size, out float lineHeight, out float pitch, out float shift,
            out float indent, out float box)
        {
            if (_windows.TryGetValue(id, out var w) && w.RunsLaid)
            {
                size = w.RunSize;
                lineHeight = w.RunNatural;
                pitch = w.RunPitch;
                shift = w.PitchedLineShift;
                indent = w.BodyIndent;
                box = w.RunBoxHeight;
                return true;
            }
            size = lineHeight = pitch = shift = indent = box = 0f;
            return false;
        }

        /// <summary>
        /// Lane B403, for the checks: where window <paramref name="id"/>'s badges stand among the body wrapper's
        /// children: 0 behind its text, 1 between the text and its fill (the heavy style); -1 none.
        /// </summary>
        internal int RunLayerForTest(int id) =>
            _windows.TryGetValue(id, out var w) && w.RunBoxes.parent == w.BodyWrap
                ? w.BodyWrap.IndexOf(w.RunBoxes) : -1;

        /// <summary>
        /// Lane B403, for the checks: places every shown window and lays out its key runs, as a frame does after its
        /// layout pass.
        /// </summary>
        internal void PlaceForTest()
        {
            foreach (var w in _windows.Values)
                if (w.Shown) w.PlaceAndSync();
        }

        // lane B463b (airship-map-design): the owners holding game message windows hidden, each with its held windows
        // as bits (window N: 1 << N). Static: a hold placed before its window is made holds it when it is.
        private static readonly Dictionary<object, uint> HiddenWindowHolds = new();

        /// <summary>
        /// Lane B463b (airship-map-design): <paramref name="owner"/> holds game message window
        /// <paramref name="window"/> (0..31, the <c>message-N</c> panel) hidden; <paramref name="hide"/> false releases
        /// its hold. E.g. the Airship NavMap's HELP line under FFXU's own screen. The window is not drawn while any
        /// owner holds it, its layout kept, so the game's showing it again is no relayout. The game's own show/hide
        /// (the panel's <c>display</c>) stays as it is.
        /// </summary>
        internal static void HideMessageWindow(object owner, int window, bool hide)
        {
            if (owner == null || (uint)window >= 32u) return;
            uint bit = 1u << window;
            HiddenWindowHolds.TryGetValue(owner, out uint mask);
            uint next = hide ? mask | bit : mask & ~bit;
            if (next == mask) return;
            if (next != 0) HiddenWindowHolds[owner] = next;
            else HiddenWindowHolds.Remove(owner);
            Ui.Instance?.Messages?.SyncWindowHold(window);
        }

        /// <summary>
        /// Lane B463b: true while any owner holds game message window <paramref name="window"/> hidden
        /// (<see cref="HideMessageWindow"/>).
        /// </summary>
        internal static bool WindowHiddenByOwner(int window)
        {
            if ((uint)window >= 32u) return false;
            uint bit = 1u << window;
            foreach (uint mask in HiddenWindowHolds.Values)
                if ((mask & bit) != 0) return true;
            return false;
        }

        /// <summary>
        /// Lane B463b: whether a game message window draws: the game has it shown and no owner holds it hidden.
        /// </summary>
        internal static bool ShouldDrawMessageWindow(bool shown, bool hiddenByOwner) => shown && !hiddenByOwner;

        /// <summary>
        /// Lane B463b: an owner's hold on one window's plate (<paramref name="panel"/>): hidden is not drawn, but
        /// keeps its layout and its <c>display</c>, the game's own show/hide. Written only when it changes.
        /// </summary>
        internal static void ApplyOwnerHide(VisualElement panel, bool hiddenByOwner)
        {
            if (hiddenByOwner)
            {
                if (panel.style.visibility.value != Visibility.Hidden) panel.style.visibility = Visibility.Hidden;
            }
            else if (panel.style.visibility.value == Visibility.Hidden) panel.style.visibility = StyleKeyword.Null;
        }

        /// <summary>
        /// Lane B463b: window <paramref name="window"/>'s plate takes the owners' hold as it stands, if the window is
        /// made.
        /// </summary>
        internal void SyncWindowHold(int window)
        {
            if (_windows.TryGetValue(window, out var w)) w.SyncOwnerHide();
        }

        /// <summary>Tests (lane B463b): no owner holds a game message window hidden.</summary>
        internal static void ClearHiddenMessageWindowsForTest() => HiddenWindowHolds.Clear();

        /// <summary>
        /// Lane B154: every window's band shown or hidden for the "Subtitle background" setting
        /// (<see cref="BandWanted"/>).
        /// </summary>
        internal void SyncBands()
        {
            foreach (var w in _windows.Values) w.SyncBand();
        }

        /// <summary>Lane B282: applies the current Subtitle size to every shown subtitle window at once.</summary>
        internal void SyncSubtitleScale()
        {
            var (mult, px) = SubtitleScaleNow();
            _lastSubMult = mult;
            _lastSubPx = px;
            bool any = false;
            foreach (var w in _windows.Values)
                if (w.Shown && w.SyncSubtitleScale(mult, px)) { w.Place(); any = true; }
            if (any) SeparateBare();
        }

        private (float Multiplier, float PxPerPt) SubtitleScaleNow()
        {
            float panel = _ui != null ? _ui.CurrentPanelScale : InterfaceScale.Current;
            var screen = SubtitleScale.CurrentScreenSize;
            float setting = SubtitleScale.EffectiveSetting;
            var layout = SafeArea.CurrentLayout;
            // Lane B322: the default is 140%, a scaled size, and this runs every frame and again for every window the
            // game updates. The pair is a pure function of these four inputs, so it is worked out when one of them
            // changes and a steady frame only compares: the default costs a frame what 100% did, where the helper
            // returned before the fit clamp.
            if (setting != _nowSetting || panel != _nowPanel || screen != _nowScreen || layout != _nowLayout)
            {
                _nowSetting = setting;
                _nowPanel = panel;
                _nowScreen = screen;
                _nowLayout = layout;
                _nowMult = SubtitleScale.MultiplierForPanel(panel, setting, screen.x, screen.y);
                _nowPx = SubtitleScale.PixelsPerPoint(panel, screen.x, screen.y);
            }
            return (_nowMult, _nowPx);
        }

        /// <summary>Tests (lane B322): the cached pair of <see cref="SubtitleScaleNow"/> as it stands.</summary>
        internal (float Multiplier, float PxPerPt) SubtitleScaleNowForTest() => SubtitleScaleNow();

        /// <summary>Tests (lane B282): whether window <paramref name="id"/> is scaled as a subtitle.</summary>
        internal bool IsSubtitleForTest(int id) => _windows.TryGetValue(id, out var w) && w.Subtitle;

        /// <summary>Tests (lane B282): whether window <paramref name="id"/> carries an inline body font size.</summary>
        internal bool HasInlineFontSizeForTest(int id) =>
            _windows.TryGetValue(id, out var w) && w.Body.style.fontSize.keyword != StyleKeyword.Null;

        /// <summary>Tests (lane B282): body font size (USS base 22 when no inline override is set).</summary>
        internal float BodyFontSizeForTest(int id) =>
            _windows.TryGetValue(id, out var w) && w.Body.style.fontSize.keyword != StyleKeyword.Null
                ? w.Body.style.fontSize.value.value : SubtitleScale.BaseBodyFontSize;

        /// <summary>Tests (lane B282): fill font size (USS base 22 when no inline override is set).</summary>
        internal float FillFontSizeForTest(int id) =>
            _windows.TryGetValue(id, out var w) && w.Fill.style.fontSize.keyword != StyleKeyword.Null
                ? w.Fill.style.fontSize.value.value : SubtitleScale.BaseBodyFontSize;

        /// <summary>Tests (lane B282): speaker font size (USS base 16/19 when no inline override is set).</summary>
        internal float SpeakerFontSizeForTest(int id) =>
            _windows.TryGetValue(id, out var w) ? w.SpeakerFontSizeForTest : SubtitleScale.BaseSpeakerFontSize;

        /// <summary>Tests (lane B282): band outset (x, y) in UI points.</summary>
        internal Vector2 BandOutsetForTest(int id) =>
            _windows.TryGetValue(id, out var w) ? w.BandOutsetForTest : new Vector2(BandOutsetX, BandOutsetY);

        /// <summary>
        /// For the checks (lane B216): how every shown bare line is drawn now, in the look of the moment: the look, the
        /// room a right-anchored bare name tag keeps (<see cref="BareNameGap"/>), and per window the heavy style, the
        /// body's font and stroke, the fill, the band and the panel's box. The line of one text must read the same in
        /// Classic and in Remastered but for <c>look</c>: nothing here depends on it.
        /// </summary>
        internal string BareStyleForTest()
        {
            var b = new System.Text.StringBuilder(160);
            b.Append("look ").Append(FFXU.Runtime.Looks.LiveLook.Classic ? "classic" : "remastered")
                .Append(" name-gap ").Append(BareNameGap(true, 3).ToString("0.#", CultureInfo.InvariantCulture));
            foreach (var w in _windows.Values)
            {
                if (!w.Shown || !w.Bare) continue;
                var body = w.Body.resolvedStyle;
                var fill = w.Fill.resolvedStyle;
                var box = w.Panel.layout;
                b.Append(" | ").Append(w.Id).Append(" heavy ").Append(w.Heavy ? "yes" : "no")
                    .Append(" font ").Append(BareFontName(body.unityFontDefinition.fontAsset))
                    .Append(" stroke ")
                    .Append(body.unityTextOutlineWidth.ToString("0.#", CultureInfo.InvariantCulture)).Append("px")
                    .Append(" fill ").Append(fill.display == DisplayStyle.Flex ? "yes" : "no")
                    .Append(" fill-stroke ")
                    .Append(fill.unityTextOutlineWidth.ToString("0.#", CultureInfo.InvariantCulture)).Append("px")
                    .Append(" band ").Append(w.Band.resolvedStyle.display == DisplayStyle.Flex ? "yes" : "no")
                    .Append(" box ").Append(Mathf.RoundToInt(box.x)).Append(',').Append(Mathf.RoundToInt(box.y))
                    .Append(' ').Append(Mathf.RoundToInt(box.width)).Append('x').Append(Mathf.RoundToInt(box.height));
            }
            return b.ToString();
        }

        /// <summary>
        /// For the checks: a body font by the face FFXU gives bare lines (<c>bold</c>: the subtitle face,
        /// <c>semibold</c>: its fallback), else by its asset's name; <c>inherited</c> when the label has none of its
        /// own.
        /// </summary>
        private string BareFontName(UnityEngine.TextCore.Text.FontAsset asset)
        {
            if (asset == null) return "inherited";
            if (_ui != null && asset == _ui.SubtitleBoldFont.value.fontAsset) return "bold";
            if (_ui != null && asset == _ui.SubtitleFont.value.fontAsset) return "semibold";
            return asset.name;
        }

        private Rect PartyRect()
        {
            if (_party == null) _party = _root.Q("battle-party");
            if (_party == null || _party.style.display.value == DisplayStyle.None) return default;
            var r = _party.layout;
            if (!float.IsFinite(r.x + r.y + r.width + r.height) || r.width <= 0 || r.height <= 0) return default;
            if (_party.parent != null && _party.parent != _root)
            {
                var p = _party.parent.layout;
                if (float.IsFinite(p.x + p.y)) { r.x += p.x; r.y += p.y; }
            }
            return r;
        }

        /// <summary>
        /// The lower-left Skip button on screen (Skip FMV, or lane B344's Skip cutscene), for subtitles to clear.
        /// </summary>
        private Rect SkipFmvRect()
        {
            Button btn = null;
            if (SkipFmvButton.Instance is { IsVisible: true } fmv) btn = fmv.ButtonElement;
            else if (SkipCutsceneButton.Instance is { IsVisible: true } scene) btn = scene.ButtonElement;
            if (btn == null) return default;
            var r = btn.worldBound;
            if (!float.IsFinite(r.x + r.y + r.width + r.height) || r.width <= 0 || r.height <= 0) return default;
            var rb = _root.worldBound;
            if (float.IsFinite(rb.x + rb.y)) { r.x -= rb.x; r.y -= rb.y; }
            return r;
        }

        private void PlaceShown()
        {
            foreach (var w in _windows.Values)
                if (w.Shown && w.UseFrameRect) w.Place();
        }

        public static string LanguageCode(byte language) => language switch
        { 0 => "jp", 2 => "fr", 3 => "sp", 4 => "de", 5 => "it", 9 => "kr", 10 => "ch", _ => "us" };
        /// <summary>
        /// The game's text as plain text: a button's code is its label in brackets (<c>[C]</c>), the form logs, the mod
        /// API and every comparison see. Lane B465: a plain text that names keys is remembered with where they are
        /// (<see cref="KeyRunText.Remember"/>), so a label that shows it through <see cref="Ui.Text"/> draws each key
        /// as a badge (<see cref="KeyRunLabel"/>), as a message window does.
        /// </summary>
        public static string Clean(string text)
        {
            var markup = new Markup(false);
            string plain = markup.Format(text);
            if (markup.Keys != null) KeyRunText.Remember(plain, markup.Keys);
            return plain;
        }
        public static string Rich(string text) => new Markup(true).Format(text);

        /// <summary>
        /// Lane B248: whether a window's text ends in a page break, i.e. another page of its message follows. The
        /// core keeps the page's last break for that (native message_text.rs: the page the game is on, from its own
        /// record). The owner, 2026-12-11: the Thunder Plains Agency's record ran together, all four pages on one
        /// screen, because every page was drawn at once.
        /// </summary>
        internal static bool HasMorePages(string text) => text.EndsWith(PageBreak, StringComparison.Ordinal);
        private const string PageBreak = "{01}";
        /// <summary>Lane B461: the mark's fade: up and down in this many seconds (it blinked before).</summary>
        internal const double MoreFadePeriod = 1.4;
        /// <summary>Lane B461: the mark never fades below this: the page's end stays readable.</summary>
        internal const float MoreMinOpacity = 0.2f;
        /// <summary>The mark's triangle beside a 22 pt body: its base and its height, in points.</summary>
        private const float MoreW = 10f, MoreH = 6f;
        /// <summary>
        /// The mark's inset inside a plate's bottom right corner; how far it sits beside a bare line.
        /// </summary>
        private const float MoreInset = 8f, MoreOutset = 6f;

        /// <summary>
        /// Lane B461: the mark's opacity at <paramref name="seconds"/>: a raised cosine (eased at both ends) between
        /// <see cref="MoreMinOpacity"/> and 1. Pure: the tests take the same fade as the game.
        /// </summary>
        internal static double MoreOpacity(double seconds)
        {
            double t = (seconds % MoreFadePeriod) / MoreFadePeriod;
            if (t < 0) t += 1;
            return MoreMinOpacity + (1 - MoreMinOpacity) * 0.5 * (1 - Math.Cos(2 * Math.PI * t));
        }

        /// <summary>
        /// Lane B461: the mark at one device size: its triangle, the room left around it for the text's stroke and
        /// shadow, and the colours taken from the body's own style.
        /// </summary>
        internal struct MoreLook
        {
            /// <summary>The texture's size and the room on every side of the triangle: device pixels.</summary>
            public int Width, Height, Pad;
            /// <summary>The stroke's reach outside the triangle's edge, the shadow's offset and blur: device
            /// pixels.</summary>
            public float Outline, ShadowX, ShadowY, Blur;
            public Color Face, OutlineColor;
            public Color32 Shadow;
        }

        /// <summary>
        /// Lane B461: the mark's pixels (<see cref="MoreLook"/>): a triangle with its base on the bottom row and its
        /// point up, under the text's stroke (a font's outline: half its width outside the edge) and its shadow, each
        /// edge anti-aliased over one device pixel. Pure, for the tests.
        /// </summary>
        internal static Color32[] MorePixels(in MoreLook look)
        {
            int w = look.Width, h = look.Height;
            var px = new Color32[w * h];
            float cx = w * 0.5f, half = (w - 2 * look.Pad) * 0.5f;
            var a = new Vector2(cx, h - look.Pad);
            var b = new Vector2(cx - half, look.Pad);
            var c = new Vector2(cx + half, look.Pad);
            bool shadow = look.Shadow.a > 0 && (look.Blur > 0f || look.ShadowX != 0f || look.ShadowY != 0f);
            const int N = 3, All = N * N;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float r = 0f, g = 0f, bl = 0f, al = 0f;
                    for (int j = 0; j < N; j++)
                        for (int i = 0; i < N; i++)
                        {
                            var pnt = new Vector2(x + (i + 0.5f) / N, y + (j + 0.5f) / N);
                            float d = TriangleDistance(pnt, a, b, c);
                            Color col = look.Face;
                            float cov = Cover(d, 1f);
                            float stroke = Cover(d - look.Outline, 1f);
                            if (stroke > cov) { cov = stroke; col = look.OutlineColor; }
                            if (shadow)
                            {
                                var q = new Vector2(pnt.x - look.ShadowX, pnt.y - look.ShadowY);
                                float sh = Cover(TriangleDistance(q, a, b, c) - look.Blur * 0.5f, look.Blur);
                                if (sh > cov)
                                {
                                    float under = sh * (1f - cov);
                                    r += look.Shadow.r / 255f * under; g += look.Shadow.g / 255f * under;
                                    bl += look.Shadow.b / 255f * under; al += under;
                                }
                            }
                            r += col.r * cov; g += col.g * cov; bl += col.b * cov; al += cov;
                        }
                    if (al <= 0f) continue;
                    px[y * w + x] = new Color32(ToByte(r / al), ToByte(g / al), ToByte(bl / al), ToByte(al / All));
                }
            return px;
        }

        private static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);

        /// <summary>How much of a point a shape covers: whole inside it, fading out over <paramref name="width"/>
        /// px.</summary>
        private static float Cover(float distance, float width) =>
            Mathf.Clamp01(0.5f - distance / (width > 0.5f ? width : 1f));

        /// <summary>The distance from <paramref name="p"/> to a triangle (negative inside it).</summary>
        private static float TriangleDistance(Vector2 p, Vector2 p0, Vector2 p1, Vector2 p2)
        {
            var e0 = p1 - p0; var e1 = p2 - p1; var e2 = p0 - p2;
            var v0 = p - p0; var v1 = p - p1; var v2 = p - p2;
            var q0 = v0 - e0 * Mathf.Clamp01(Vector2.Dot(v0, e0) / Vector2.Dot(e0, e0));
            var q1 = v1 - e1 * Mathf.Clamp01(Vector2.Dot(v1, e1) / Vector2.Dot(e1, e1));
            var q2 = v2 - e2 * Mathf.Clamp01(Vector2.Dot(v2, e2) / Vector2.Dot(e2, e2));
            float s = Mathf.Sign(e0.x * e2.y - e0.y * e2.x);
            float dd = Mathf.Min(Mathf.Min(Vector2.Dot(q0, q0), Vector2.Dot(q1, q1)), Vector2.Dot(q2, q2));
            float side = Mathf.Min(Mathf.Min(s * (v0.x * e0.y - v0.y * e0.x), s * (v1.x * e1.y - v1.y * e1.x)),
                s * (v2.x * e2.y - v2.y * e2.x));
            return -Mathf.Sqrt(dd) * Mathf.Sign(side);
        }

        /// <summary>
        /// Lane B167: UI points per PS2 x unit at the panel's reference size (1280 wide, a 16:9 frame: 1280 / 512).
        /// </summary>
        internal const float ReferencePenScale = 1280f / 512f;

        /// <summary>
        /// Lane B167: UI points per PS2 x unit in <paramref name="view"/>. The game puts its text columns
        /// (<c>{07:40..bf}</c>, <c>{07:e1..ef}</c>) in the 512-unit width of its 2D frame, the centred 16:9
        /// <see cref="DesignFrame"/> its glyphs are sized by; FFXU's text has that size too, so the columns follow it.
        /// </summary>
        internal static float PenScale(Vector2 view)
        {
            var frame = DesignFrame(view);
            return frame.width > 0 && float.IsFinite(frame.width) ? frame.width / 512f : ReferencePenScale;
        }

        /// <summary>
        /// Lane B167: the game's message line pitch (16 PS2 rows, <c>0x10</c> a line) in UI points in
        /// <paramref name="view"/>, through the 416 rows of <see cref="DesignFrame"/>: 27.7 at 1280x720.
        /// </summary>
        internal static float GameLinePitch(Vector2 view)
        {
            var frame = DesignFrame(view);
            return frame.height > 0 && float.IsFinite(frame.height) ? 16f * frame.height / 416f : 16f * 720f / 416f;
        }

        /// <summary>
        /// Lane B167: a blitzball window with more than one line (its body lines plus its rows) is laid out at the
        /// game's line pitch, so its lines sit beside the game's own 2D rows (the half-time menu's LF..KP and Lv
        /// columns, the encounter log). A one-line window (a name tag) keeps FFXU's line box.
        /// </summary>
        internal static bool UsesGamePitch(bool blitzWindow, string body, int rows) =>
            blitzWindow && LineCount(body) + rows > 1;

        /// <summary>
        /// Lane B337: a centred bare subtitle inside a blitzball event (Window 0 announcer/farewell dialogue at
        /// Anchor 4, or a core-marked commentary line at Anchor 4) is not aligned to 2D stat rows and must not be
        /// forced onto game pitch (which blocked speaker splitting and subtitle scaling).
        /// </summary>
        internal static bool IsBlitzCentredSubtitle(
            int window, bool bare, FFXU.Interop.MessageWindowFrame frame, int choice, int optionFlags, int shownRows,
            bool marked) =>
            bare && frame.Kind == 1 && frame.Anchor == 4 && choice < 0 && optionFlags == 0 && shownRows == 0
            && (window == 0 || marked);

        /// <summary>
        /// Lane B180 (owner 2026-12-10 00:39, "names not aligned once selected"): the game draws a window's text lines
        /// and its rows in one column, its hand cursor left of them. Assign Positions takes the row mark off each
        /// player
        /// placed (blue, then never picked), so the ones placed before the first row become body lines; FFXU drew the
        /// body at the window's edge and the rows after their cursor cell, and a name jumped left when picked. A
        /// blitzball window at the game's pitch with a one-column list starts its body where the rows' text starts.
        /// </summary>
        internal static bool BodyAtRowText(bool pitched, int rows, bool grid) => pitched && rows > 0 && !grid;

        /// <summary>
        /// Where a row's text starts in its row (UI points): the row's edge and padding (<c>.ui-row</c>) and the cursor
        /// cell (<c>.ui-cursor</c>); the body's indent until the rows are laid out and can be measured.
        /// </summary>
        internal const float RowTextIndent = UiRowEdge + UiRowPadding + UiCursorWidth;
        internal const float UiRowEdge = 3f, UiRowPadding = 10f, UiCursorWidth = 22f;

        /// <summary>
        /// The body's indent from a measured row text start (<paramref name="measured"/>, NaN unknown).
        /// </summary>
        internal static float BodyIndent(float measured) =>
            float.IsFinite(measured) && measured > 0f && measured < 4f * RowTextIndent ? measured : RowTextIndent;

        /// <summary>The lines a laid-out body has (0 for none).</summary>
        internal static int LineCount(string body)
        {
            if (string.IsNullOrEmpty(body)) return 0;
            int n = 1;
            foreach (char c in body) if (c == '\n') n++;
            return n;
        }

        /// <summary>
        /// Lane B167: the room a bare name tag the script puts by its right edge (anchors 2 and 3, the blitzball names
        /// left of their stat rows) keeps from the point, so a name ("グラーブ") doesn't touch the row's first digit.
        /// Sideways only: the tag stays on its row. Lane B216: in both looks (it was Remastered's only).
        /// </summary>
        internal static float BareNameGap(bool bare, int anchor) =>
            bare && (anchor == 2 || anchor == 3) ? BareNameGapPoints : 0f;

        internal const float BareNameGapPoints = 6f;

        /// <summary>
        /// Lane B167: the game's message-window frame padding above and below the text, in PS2 rows, by the window's
        /// kind (the TO window's <c>u16 +4</c>, which <c>MsgSetStyle</c> sets and which picks the padding table at
        /// <c>0x00c59ed8</c>, i16 left/top/right/bottom: 0 20/10, 1 32/12, 2 16/8, 3 none, 4..11 16/8).
        /// </summary>
        internal static Vector2Int GamePaddingRows(int kind) => kind switch
        {
            0 => new Vector2Int(10, 10),
            1 => new Vector2Int(12, 12),
            3 => Vector2Int.zero,
            _ => new Vector2Int(8, 8),
        };

        /// <summary>
        /// Lane B167: the panel's top and bottom padding (UI points) that puts a pitched window's first line where the
        /// game's is: the game's frame padding through the 416 rows of <see cref="DesignFrame"/>, less the plate's top
        /// border (3) and bottom border (1) when it has one.
        /// </summary>
        internal static Vector2 GameVerticalPadding(int kind, Vector2 view, bool bare)
        {
            var frame = DesignFrame(view);
            float sy = frame.height > 0 && float.IsFinite(frame.height) ? frame.height / 416f : 720f / 416f;
            var rows = GamePaddingRows(kind);
            float top = rows.x * sy - (bare ? 0f : 3f), bottom = rows.y * sy - (bare ? 0f : 1f);
            return new Vector2(Mathf.Max(0f, top), Mathf.Max(0f, bottom));
        }

        /// <summary>
        /// Review of lane B167: the farthest pen column (<c>{07:40..bf}</c>, x = <c>4 × arg - 0x100</c>) in a game
        /// text, in PS2 units; -1 when it has none.
        /// </summary>
        internal static int PenReach(string text)
        {
            int reach = -1;
            if (string.IsNullOrEmpty(text)) return reach;
            for (int i = text.IndexOf("{07:", StringComparison.Ordinal); i >= 0 && i + 6 < text.Length;
                 i = text.IndexOf("{07:", i + 4, StringComparison.Ordinal))
            {
                if (text[i + 6] != '}' || !HexByte(text.AsSpan(i + 4, 2), out byte arg)) continue;
                if (arg >= 0x40 && arg < 0xc0) reach = Math.Max(reach, (arg - 0x40) * 4);
            }
            return reach;
        }

        /// <summary>
        /// Review of lane B167: the widest a message panel may be, in UI points. A text with pen columns lays them out
        /// in the game's 512-unit frame (<see cref="PenScale"/>), so it may be as wide as that frame (the scout list's
        /// last column is at 288 units, its window 400 wide, 1000 pt at 1280x720): the 68% of the view every other
        /// window keeps wrapped its last name onto a line of its own. NaN: no columns, the 68%.
        /// </summary>
        internal static float ColumnMaxWidth(int penReach, Vector2 view)
        {
            if (penReach < 0 || !(view.x > 0) || !(view.y > 0) || !float.IsFinite(view.x + view.y)) return float.NaN;
            var frame = DesignFrame(view);
            return Mathf.Max(view.x * DefaultMaxShare, Mathf.Min(view.x, frame.width) - 2f * EdgeMargin);
        }

        internal const float DefaultMaxShare = 0.68f;

        /// <summary>Lane B280: the 68% at 100% Interface scale; at a smaller one the box keeps its width in panel
        /// units (<see cref="ScaledBox"/>), so a line wraps where it does at 100%, not 2.5× as long at 40%.</summary>
        internal static float DefaultShare(float grow) =>
            ScaledBox.Share(DefaultMaxShare, Mathf.Min(1f, grow), DefaultMaxShare);

        private static float DefaultShareNow() => DefaultShare(ScaledBox.Grow());

        /// <summary>
        /// Lane B167: the rich-text tag that puts a label's lines <paramref name="pitch"/> points apart.
        /// </summary>
        internal static string PitchLineTag(float pitch) =>
            "<line-height=" + (Mathf.Round(pitch * 10f) / 10f).ToString("0.#", CultureInfo.InvariantCulture) + "px>";

        /// <summary>
        /// Lane B299 (the owner 2026-12-13 22:19 and 22:21, 70% Interface scale: "the subtitles here aren't
        /// aligned"): how far a pitched body's lines move down so each sits in the middle of its pitch-high band, where
        /// a row's text sits (rows are pitch-high boxes with their text centred) and where the game's own 2D labels
        /// beside them are (LF..GL, the bracket's bars). The body is one label whose lines are <paramref name="pitch"/>
        /// apart from its top, its first line's box at the top: without this its text sat (pitch - line height) / 2
        /// too high, 3 points at 100% (1280x720) and more as the Interface scale shrinks the font while the game's
        /// pitch stays, 12 px at the owner's 70% on 1364 rows. <paramref name="lineHeight"/> is the font's own line
        /// height at its size (one line measured); 0 when unknown or the lines fill the pitch.
        /// </summary>
        internal static float PitchedLineOffset(float pitch, float lineHeight) =>
            float.IsFinite(pitch) && float.IsFinite(lineHeight) && lineHeight > 0f && pitch > lineHeight
                ? (pitch - lineHeight) * 0.5f
                : 0f;

        public static (string Body, string[] Options, int Cursor, RowLines Lines) Layout(
            string text, int options, int choice) =>
            Layout(text, options, choice, ReferencePenScale);

        /// <summary>
        /// Lane B180: a window's rows as drawn, when the game shows lines among them that its cursor never stops on (no
        /// row mark: bltz0200's Assign Positions lists the players already placed so, in blue, between the ones to
        /// pick). <see cref="Row"/> is each line's row in the game's list, -1 for a line that is only shown.
        /// </summary>
        public sealed class RowLines
        {
            public readonly string[] Text;
            public readonly int[] Row;
            internal RowLines(List<string> text, List<int> row) { Text = text.ToArray(); Row = row.ToArray(); }
            /// <summary>The line the game's row <paramref name="row"/> is drawn on, -1 none.</summary>
            public int LineOf(int row) => row < 0 ? -1 : Array.IndexOf(Row, row);
        }

        /// <param name="penScale">
        /// UI points per PS2 x unit for the game's text columns (<see cref="PenScale"/>).
        /// </param>
        /// <returns>
        /// The body, the rows the game's cursor walks, its row, and (lane B180) the lines as drawn when the game shows
        /// lines among its rows that are never picked (null when every line is a row).
        /// </returns>
        public static (string Body, string[] Options, int Cursor, RowLines Lines) Layout(
            string text, int options, int choice,
            float penScale)
        {
            var format = new Markup(true, penScale);
            if (choice < 0 || options <= 0) return (format.Format(text), Array.Empty<string>(), -1, null);
            var marks = RowMarks(text, options);
            var rows = new string[options];
            RowLines lines = null;
            string body;
            if (marks != null)
            {
                // lane B180: the rows in the game's order (their marks), each the text up to the next mark in the text,
                // without the pen moves that place the next one (the Set Techs grid lists its rows column by column,
                // three marks a line); the lines after a row's own that carry no mark are shown, never picked
                // lane B299: the markup's colour carries from piece to piece, as the game's pen colour carries
                // through its text, so every piece goes through it once and in the text's order: a line with
                // nothing to read is still formatted for its codes (Assign Positions ends each run of placed, blue
                // players with "{0a:41}" alone on the line before the next row's mark; skipping it left the next
                // unplaced players blue, the owner,
                // 2026-12-13 22:21), and a line shown earlier is never formatted a second time
                List<string> shownText = null;
                List<int> shownRow = null;
                var formatted = new string[marks.Length];
                body = format.Format(text.Substring(0, marks[0].Start));
                for (int k = 0; k < marks.Length; k++)
                {
                    int end = k + 1 < marks.Length ? marks[k + 1].Start : text.Length;
                    string raw = RowText(text, marks[k].End, end);
                    int index = marks[k].Index < options ? marks[k].Index : -1;
                    int br = raw.IndexOf('\n');
                    string own = br < 0 ? raw : RowText(raw, 0, br);
                    string row = format.Format(own);
                    formatted[k] = row;
                    if (index >= 0) rows[index] = row;
                    List<string> extras = null;
                    if (br >= 0)
                    {
                        foreach (var extra in raw.Substring(br + 1).Split('\n'))
                        {
                            string rawLine = RowText(extra, 0, extra.Length);
                            string line = format.Format(rawLine);
                            if (IsBlank(Clean(rawLine))) continue;
                            extras ??= new List<string>();
                            extras.Add(line);
                        }
                    }
                    if (extras == null && index >= 0)
                    {
                        shownText?.Add(row); shownRow?.Add(index);
                        continue;
                    }
                    if (shownText == null)
                    {
                        // the lines so far were each a row
                        shownText = new List<string>(); shownRow = new List<int>();
                        for (int j = 0; j < k; j++)
                        {
                            shownText.Add(formatted[j]);
                            shownRow.Add(marks[j].Index < options ? marks[j].Index : -1);
                        }
                    }
                    shownText.Add(row); shownRow!.Add(index);
                    if (extras != null)
                        foreach (var line in extras)
                        {
                            shownText.Add(line); shownRow.Add(-1);
                        }
                }
                if (shownText != null) lines = new RowLines(shownText, shownRow!);
            }
            else
            {
                // Some windows do not mark their rows; those put the options on the last lines.
                var all = text.Trim('\r', '\n', ' ').Split('\n');
                if (options > all.Length) return (format.Format(text), Array.Empty<string>(), -1, null);
                int first = all.Length - options;
                body = format.Format(string.Join("\n", all, 0, first));
                for (int i = 0; i < options; i++) rows[i] = format.Format(all[first + i]);
            }
            return (body, rows, choice < options ? choice : -1, lines);
        }

        /// <summary>
        /// A row's mark (<c>{10:xx}</c>) in the text: its row, where it is, its line and its pen column.
        /// </summary>
        internal struct RowMark
        {
            internal int Index, Start, End, Line;
            /// <summary>
            /// The pen's x in PS2 units where the row starts (<c>{07:40..bf}</c> before it on its line; 0 none).
            /// </summary>
            internal int PenX;
        }

        /// <summary>The most row marks a text may carry (<c>{10:30}</c>..<c>{10:7f}</c>).</summary>
        internal const int MaxMarks = 0x50;

        /// <summary>
        /// Lane B180: every row mark (<c>{10:30+r}</c>) in text order, or null unless the game's rows 0..<paramref
        /// name="options"/>-1 are each marked once and any marks past them follow on (then the rows are the last
        /// lines).
        /// Before, the marks had to come in row order and the rows stopped at the game's count, so a window that lists
        /// its rows in columns (bltz0200's Set Techs: rows 0, 10, 20 on its first line) lost all its rows and its
        /// cursor
        /// (the owner, 2026-12-09 19:06), and the lines marked past the game's rows ran into the last row (Assign
        /// Positions' placed players drawn over each other, 2026-12-10 00:39).
        /// </summary>
        internal static RowMark[] RowMarks(string text, int options)
        {
            if (string.IsNullOrEmpty(text) || options <= 0 || options > MaxMarks) return null;
            RowMark[] marks = null;
            ulong seenLow = 0, seenHigh = 0;
            int found = 0, top = -1, line = -1, pen = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n') { if (line >= 0) line++; pen = 0; continue; }
                if (c != '{') continue;
                if (i + 1 < text.Length && text[i + 1] == '{') { i++; continue; }
                if (i + 6 >= text.Length || text[i + 6] != '}' || text[i + 3] != ':'
                    || !HexByte(text.AsSpan(i + 4, 2), out byte arg))
                    continue;
                if (text[i + 1] == '0' && text[i + 2] == '7')
                {
                    if (arg >= 0x40 && arg < 0xc0) pen = (arg - 0x40) * 4;
                    continue;
                }
                if (text[i + 1] != '1' || text[i + 2] != '0' || arg < 0x30 || arg - 0x30 >= MaxMarks) continue;
                int row = arg - 0x30;
                ulong bit = 1UL << (row & 63);
                if (row < 64 ? (seenLow & bit) != 0 : (seenHigh & bit) != 0) return null;
                if (row < 64) seenLow |= bit; else seenHigh |= bit;
                if (line < 0) line = 0;
                marks ??= new RowMark[MaxMarks];
                marks[found++] = new RowMark { Index = row, Start = i, End = i + 7, Line = line, PenX = pen };
                top = Math.Max(top, row);
                i += 6;
            }
            // the game's rows each once, and the extra lines numbered on from them without a gap
            if (marks == null || found != top + 1 || top + 1 < options) return null;
            Array.Resize(ref marks, found);
            return marks;
        }

        /// <summary>
        /// A row's text between its mark and the next: the trailing pen moves and blank lines dropped.
        /// </summary>
        private static string RowText(string text, int from, int to)
        {
            while (true)
            {
                while (to > from && (text[to - 1] == '\n' || text[to - 1] == '\r' || text[to - 1] == ' ')) to--;
                if (to - from >= 7 && text[to - 1] == '}' && text[to - 7] == '{'
                    && text[to - 6] == '0' && text[to - 5] == '7'
                    && text[to - 4] == ':' && !(to - 8 >= from && text[to - 8] == '{'))
                { to -= 7; continue; }
                break;
            }
            return text.Substring(from, to - from);
        }

        /// <summary>
        /// Lane B180: where each row of a window that lays its rows in columns sits (its line under the first row line,
        /// its pen x in PS2 units), in row order; null for a plain one-column list. The game's cursor still walks the
        /// rows in their order (Up/Down and Left/Right step one, TOFuncPadMessageSelect), only the drawing is a grid.
        /// </summary>
        internal static (int Line, int PenX)[] RowCells(string text, int options)
        {
            var marks = RowMarks(text, options);
            if (marks == null || marks.Length != options) return null;
            bool grid = false;
            for (int k = 1; k < marks.Length && !grid; k++)
                grid = marks[k].Line == marks[k - 1].Line || marks[k].PenX != marks[0].PenX;
            if (!grid) return null;
            int first = marks[0].Line;
            var cells = new (int, int)[options];
            foreach (var m in marks) cells[m.Index] = (m.Line - first, m.PenX);
            return cells;
        }

        /// <summary>
        /// Lane B180: the boxes of <see cref="RowCells"/> in the row list (UI points): a column per pen x, as wide as
        /// the gap to the next (the last as wide as the widest), a line per <paramref name="rowHeight"/>.
        /// </summary>
        internal static Rect[] CellRects((int Line, int PenX)[] cells, float penScale, float rowHeight)
        {
            if (cells == null || cells.Length == 0 || !(rowHeight > 0) || !(penScale > 0)) return null;
            var columns = new List<int>();
            foreach (var c in cells) if (!columns.Contains(c.PenX)) columns.Add(c.PenX);
            columns.Sort();
            float widest = 0f;
            for (int k = 0; k + 1 < columns.Count; k++)
                widest = Mathf.Max(widest, (columns[k + 1] - columns[k]) * penScale);
            if (widest <= 0f) widest = 160f;
            var rects = new Rect[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                int k = columns.IndexOf(cells[i].PenX);
                float x = (columns[k] - columns[0]) * penScale;
                float w = k + 1 < columns.Count ? (columns[k + 1] - columns[k]) * penScale : widest;
                rects[i] = new Rect(x, cells[i].Line * rowHeight, w, rowHeight);
            }
            return rects;
        }

        private static bool HexByte(ReadOnlySpan<char> s, out byte value) =>
            byte.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);

        // The game's text colours: the tint FFX.exe gives each face nibble of the TO pen (lane B376: its table of glyph
        // tints at 0x00b5f890, one entry per nibble, each a lo and a hi tint that shade a glyph; FFXU's flat text takes
        // the hi one). A colour code's low nibble less one is the face, its high nibble less four the echo behind it.
        // The shipped texts, in all eight languages, use six faces: 0 white (the text's own colour), 1 grey (dimmed
        // names, a choice not open), 2 yellow (every heading), 3 red (the opposing team's side), 6 pink, 7 cyan (the
        // selected action command). No shipped text uses 4, 5 or 8-15: 4 is the game's white again, 8-15 tint its
        // shadow shape (a silhouette there, so dark).
        // Index 6 (code low nibble 7, pen 0x56): the game's own text uses it only around each Al Bhed Primer letter
        // ("{0a:97}X{0a:41}" in the event texts), and its Al Bhed windows draw known letters and names in it (B47).
        private static readonly string[] Palette = {
            null, "#8c8c8c", "#ffd800", "#ff4324", null, "#333333", "#ff8be0", "#39ecf7",
            "#1a1a1a", "#1a1a1a", "#cccccc", "#f20000", "#162b79", "#390808", "#21087d", "#007188"
        };

        // The game's "highlighted in blue" (its blitzball help): {0a:b1} keeps the white face and puts the cyan echo
        // (nibble 7) behind it. FFXU draws its text flat, so such a line takes the colour between white and that echo.
        // Any other echo behind a white face is the game's plain text, as lane B47 left untranslated Al Bhed ({0a:a1}).
        private const string Highlight = "#9cf6fb";

        /// <summary>
        /// The flat colour of a pen: its face's, else the highlight over a white face, else the default.
        /// </summary>
        private static string Tint(int face, int echo) => Palette[face] ?? (echo == 7 ? Highlight : null);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static readonly HashSet<string> UnknownCodes = new();
        // Pen (07) arguments are logged once each, one flag per argument byte: no allocation once seen.
        private static readonly bool[] UnknownPen = new bool[256];
#endif
        /// <summary>
        /// Forgets which codes were logged, so a test's expected warning doesn't depend on test order.
        /// </summary>
        internal static void ResetUnknownLogForTest()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            UnknownCodes.Clear();
            System.Array.Clear(UnknownPen, 0, UnknownPen.Length);
#endif
        }
        /// <summary>
        /// Logs an unhandled code once in the editor and development builds: by opcode, so a variable argument is
        /// not logged again for each value.
        /// </summary>
        private static void Unknown(ReadOnlySpan<char> token)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            int colon = token.IndexOf(':');
            var key = colon < 0 ? token : token.Slice(0, colon);
            foreach (var known in UnknownCodes) if (key.SequenceEqual(known.AsSpan())) return;
            UnknownCodes.Add(key.ToString());
            Debug.LogWarning($"FFXU: unhandled game text code {{{token.ToString()}}}");
#endif
        }

        /// <summary>A pen code (07) whose argument is not drawn: logged once per argument (lane B16 slice 2).</summary>
        private static void UnknownPenArgument(byte arg)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (UnknownPen[arg]) return;
            UnknownPen[arg] = true;
            Debug.LogWarning("FFXU: unhandled game text code {07:"
                + arg.ToString("x2", CultureInfo.InvariantCulture) + "}");
#endif
        }

        private sealed class Markup
        {
            private readonly bool _rich;
            private readonly float _pen;
            // lane B403: the look's key colour (Classic draws its keys white, as its key badges are)
            private readonly bool _classic;
            // lane B376: the TO pen's two colour nibbles, as TOSetDrawInfo keeps them: the face and the echo behind it
            private int _face;
            private int _echo;
            /// <summary>
            /// Lane B465: in a plain text, where each key's <c>[label]</c> stands (its <c>[</c> and just past its
            /// <c>]</c>); null when it names none.
            /// </summary>
            internal List<int> Keys { get; private set; }
            internal Markup(bool rich, float penScale = ReferencePenScale)
            {
                _rich = rich;
                _pen = penScale > 0 && float.IsFinite(penScale) ? penScale : ReferencePenScale;
                _classic = FFXU.Runtime.Looks.LiveLook.Classic;
            }

            // a PS2 x distance as UI points (invariant digits: a rich-text tag, not a number shown)
            private string Points(int units) =>
                (Mathf.Round(units * _pen * 10f) / 10f).ToString("0.#", CultureInfo.InvariantCulture);

            internal string Format(string text)
            {
                var output = new StringBuilder();
                string color = null;
                bool align = false;
                bool digitCursor = false;
                // lane B403: the last thing written was a key's run (two in a row get a thin space between)
                bool keyClosed = false;
                text = text.Trim('\r', '\n', ' ');
                void Span()
                {
                    if (!_rich || digitCursor) return;
                    string tint = Tint(_face, _echo);
                    if (color == tint) return;
                    if (color != null) output.Append("</color>");
                    color = tint;
                    if (color != null) output.Append("<color=").Append(color).Append('>');
                }
                void BeginDigitCursor()
                {
                    if (!_rich || digitCursor) return;
                    if (color != null) { output.Append("</color>"); color = null; }
                    // Lane B47 (step 6): match the game's teal digit highlight box (0x80008080) in FFXU's palette
                    output.Append("<mark=#2bb6c966 padding=\"4,4,1,1\"><color=#ffe085><b><u>");
                    digitCursor = true;
                    keyClosed = false;
                }
                void EndDigitCursor()
                {
                    if (!digitCursor) return;
                    output.Append("</u></b></color></mark>");
                    digitCursor = false;
                }
                void EndLine()
                {
                    EndDigitCursor();
                    keyClosed = false;
                    if (color != null) { output.Append("</color>"); color = null; }
                    if (align) { output.Append("</align>"); align = false; }
                }
                // Lane B403: a button's label. Rich: a glyph run in the line's own text (<see cref="KeyRunText"/>),
                // bold in the look's key colour between two no-break spaces that pad its badge, so it has the line's
                // size and sits on its baseline (the window sets a badge behind each run, Window.SyncRuns). Two keys
                // the game writes one after the other get a thin space between their runs. Plain: in brackets.
                void Button(string label)
                {
                    Span();
                    if (!_rich)
                    {
                        (Keys ??= new List<int>(4)).Add(output.Length);
                        output.Append('[').Append(label).Append(']');
                        Keys.Add(output.Length);
                        return;
                    }
                    if (keyClosed) output.Append(KeyRunText.Thin);
                    output.Append(KeyRunText.Pad).Append(KeyRunText.Open(_classic)).Append(label)
                        .Append(KeyRunText.Unbold).Append(KeyRunText.Pad);
                    keyClosed = true;
                }
                void Glyph(char c)
                {
                    if (c == '\r') return;
                    if (c == '\n') { EndLine(); output.Append(c); return; }
                    Span();
                    // review of B465: a colon or a stop keeps clear of the badge just before it
                    if (_rich && keyClosed && KeyRunText.HugsKey(c)) output.Append(KeyRunText.Thin);
                    if (_rich && c == '<') output.Append("<noparse><</noparse>");
                    else output.Append(c);
                    keyClosed = false;
                }
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if ((c == '{' || c == '}') && i + 1 < text.Length && text[i + 1] == c)
                    { Glyph(c); i++; continue; }
                    if (c != '{') { Glyph(c); continue; }
                    int end = text.IndexOf('}', i + 1);
                    if (end < 0) { Glyph(c); continue; }
                    var token = text.AsSpan(i + 1, end - i - 1);
                    i = end;
                    if ((token.Length != 2 && token.Length != 5) || !HexByte(token.Slice(0, 2), out byte code))
                    {
                        // Legacy display names (the native codec emits hex, not these aliases).
                        if (!token.SequenceEqual("COLOR".AsSpan()) && !token.SequenceEqual("END".AsSpan()))
                            Unknown(token);
                        continue;
                    }
                    byte arg = 0;
                    if (token.Length == 5 && (token[2] != ':' || !HexByte(token.Slice(3), out arg)))
                    { Unknown(token); continue; }
                    switch (code)
                    {
                        case 0x07:
                            // lane B403: a pen move or a pen space is a gap of its own between two keys
                            keyClosed = false;
                            if (arg == 0x31 || arg == 0x38)
                            {
                                // Restarting a printed line resets its pen, not the entire message.
                                if (output.Length != 0 && output[output.Length - 1] != '\n') Glyph('\n');
                            }
                            else if (arg == 0x32)
                            {
                                // Right-aligns the rest of the line (plain text keeps it as it is).
                                if (_rich && !align) { EndLine(); output.Append("<align=right>"); align = true; }
                            }
                            else if (arg >= 0x40 && arg < 0xc0)
                            {
                                // the pen to x = arg * 4 - 0x100 PS2 units from the line's start (lane B167: in PS2
                                // units scaled to the text's frame; UI points before put the results' scores inside the
                                // team names, 2.5x too close)
                                if (_rich) output.Append("<pos=").Append(Points((arg - 0x40) * 4)).Append("px>");
                                else output.Append('\t');
                            }
                            else if (arg > 0xe0 && arg < 0xf0)
                            {
                                if (_rich) output.Append("<space=").Append(Points(arg - 0xe0)).Append("px>");
                                else output.Append(' ');
                            }
                            else UnknownPenArgument(arg);
                            break;
                        case 0x0a:
                        {
                            // TOSetDrawInfo: a low nibble l != 0 puts l - 1 in the face nibble, a high nibble from 4
                            // puts (n & 0xf0) - 0x40 in the echo nibble; the other nibble stays as it was (lane B376)
                            int low = arg & 0xf;
                            if (low != 0) _face = low - 1;
                            if ((arg & 0xf0) >= 0x40) _echo = ((arg & 0xf0) - 0x40) >> 4;
                            break;
                        }
                        case 0x0b:
                            // lane B29: a button icon, as the key or pad button the player has for it
                            if (FFXU.Runtime.UI.Text.ButtonCodes.Label(arg) is { } label) Button(label);
                            else Unknown(token);
                            break;
                        case 0x10:
                            // Lane B47 (step 6): selected digit in a number-entry window ({10:5e}D{10:5f})
                            if (arg == 0x5e) BeginDigitCursor();
                            else if (arg == 0x5f) EndDigitCursor();
                            break;
                        // Lane B248: a page break ({01}). The core gives a window one page of a multi-page message at a
                        // time (native message_text.rs, from the game's own record), so a page ends in its break when
                        // another follows and the window draws the game's mark that more is coming (SetMore) in its
                        // place. A break inside the text comes only from a record that does not say where its page
                        // ends: there the pages are at least paragraphs, never one line running into the next.
                        case 0x01:
                            if (i + 1 < text.Length) Glyph('\n');
                            break;
                        // Timers and choice markers are handled by the window; icon packets are not text. 08/0d are
                        // no-ops and the other group-4 bytes do not draw.
                        case 0x02: case 0x05: case 0x06: case 0x08: case 0x09:
                        case 0x0c: case 0x0d: case 0x0e: case 0x0f: case 0x11:
                        case 0x14: case 0x15: case 0x18:
                        case 0x24: case 0x25: case 0x26: case 0x27: case 0x28: case 0x29: case 0x2a: case 0x2b:
                            break;
                        default:
                            Unknown(token);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                            // A name, number or dictionary entry (group 3) the core could not expand: show where it
                            // was in development, rather than leave a silent gap; release builds draw nothing.
                            if (code >= 0x12 && code <= 0x23)
                            {
                                Glyph('[');
                                foreach (char t in token) Glyph(t);
                                Glyph(']');
                            }
#endif
                            break;
                    }
                }
                EndLine();
                // lane B465: the keys' places as the trimmed text has them
                int lead = 0;
                while (lead < output.Length && (output[lead] == '\r' || output[lead] == '\n' || output[lead] == ' '))
                    lead++;
                string result = output.ToString().Trim('\r', '\n', ' ');
                if (Keys != null)
                {
                    int kept = 0;
                    for (int k = 0; k + 1 < Keys.Count; k += 2)
                    {
                        int start = Keys[k] - lead, end = Keys[k + 1] - lead;
                        if (start < 0 || end > result.Length) continue;
                        Keys[kept++] = start;
                        Keys[kept++] = end;
                    }
                    Keys.RemoveRange(kept, Keys.Count - kept);
                    if (kept == 0) Keys = null;
                }
                return result;
            }
        }

        public static Vector2 Anchor(Vector2 view, Vector2 size, int x, int y) => new(
            Mathf.Clamp(x / 512f * view.x - size.x * 0.5f, 8, Mathf.Max(8, view.x - size.x - 8)),
            Mathf.Clamp(y / 448f * view.y - size.y - 16, 8, Mathf.Max(8, view.y - size.y - 8)));

        /// <summary>
        /// Lane B164 (water-edges), refined in lane B337: true for corner-anchored borderless floating labels (FFX's
        /// <c>yiWindowDrawPop</c>, Kind 1 or 2, Anchor != 4 — e.g. place names on S.S. Winno / S.S. Liki / Thunder
        /// Plains travel maps). Excludes centred (Anchor == 4) cutscene subtitles on any window (34 rooms open
        /// dialogue on Windows 1 and 2, e.g. mtgz02), battle windows, and interactive choice menus.
        /// </summary>
        internal static bool IsBorderlessLabel(
            bool battle, int window, FFXU.Interop.MessageWindowFrame frame, int optionCount) =>
            !battle && optionCount == 0 && frame.Known && (frame.Kind == 1 || frame.Kind == 2)
            && frame.Anchor != 4;

        /// <summary>
        /// Review of lane B250: the frame padding of message style 1 (<c>0x00c59ed8</c>: left/right 32, top/bottom 12
        /// TO units), the style every route-map label sets (<c>Native_MsgSetStyle(w, 1)</c> in ka/kami0000 and
        /// sw/swin0200). The script's point is the window's corner; its text starts this far inside.
        /// </summary>
        internal const float LabelInsetX = 32f, LabelInsetY = 12f;

        /// <summary>
        /// Review of lane B250: the 2D painting's rectangle in <paramref name="view"/>, as the UI prerender overlay
        /// draws it (ClassicSurface.hlsl FFX_LAYER: <see cref="MapLayers.HorizontalScale"/> wide,
        /// <see cref="Viewport.LayerScaleY"/> high, centred): the game's 16:9 scene box. Wider than the view below
        /// 16:9 (its sides cropped, as the layers are).
        /// </summary>
        internal static Rect PaintingRect(Vector2 view, float windowAspect)
        {
            float w = view.x * MapLayers.HorizontalScale(windowAspect);
            float h = view.y * Viewport.LayerScaleY(Viewport.For(windowAspect));
            return new Rect((view.x - w) * 0.5f, (view.y - h) * 0.5f, w, h);
        }

        /// <summary>
        /// Review of lane B250: UI points per TO unit inside a borderless label (its pen columns <c>{07:xx}</c>): the
        /// <see cref="AnchorBorderless"/> scale, the painting's height over 416.
        /// </summary>
        internal static float LabelPenScale(Vector2 view, float windowAspect) =>
            PaintingRect(view, windowAspect).height / 416f;

        /// <summary>
        /// The aspect the 3D and the 2D layers draw at this frame (the classic camera's, else the screen's).
        /// </summary>
        internal static float CurrentWindowAspect()
        {
            float aspect = Screen.height > 0 ? Screen.width / (float)Screen.height : MapLayers.PaintingAspect;
            if (StateView3D.ClassicCamera is { } cam && cam.pixelHeight > 0) aspect = cam.aspect;
            return aspect;
        }

        /// <summary>
        /// Lane B164 (water-edges), corrected in the review of lane B250: places a borderless field label (a type-1
        /// TO window, <c>yiWindowDrawPop</c>) whose script point is <c>(x, y)</c> in the game's 512x416 TO units,
        /// as the
        /// PC game does: <c>TOWideWindowX</c> (<c>0x008b8430</c>) maps a type-1 window's x into a box 512 x H/416 wide
        /// centred in the 16:9 scene (<c>(W - 512 hs) / 2 + x hs</c>, <c>hs = H / 416</c>), and y is <c>y hs</c>; the
        /// scene box is <see cref="PaintingRect"/>, so the names keep to the painting at every aspect. The text starts
        /// <see cref="LabelInsetX"/>, <see cref="LabelInsetY"/> inside the window, on the side the game's
        /// <paramref name="anchor"/> (0 TL, 1 BL, 2 TR, 3 BR, 4 centre) names. Before, x/512 and y/448 of the painting
        /// stretched the 4:3 box to 16:9, ignored the padding and clamped the negative x of kami00's labels (map 140
        /// is one of the maps whose type-1 windows the game leaves unclamped, <c>0x01327104</c>) to the screen edge.
        ///
        /// Lane B435: over a UI prerender overlay without a sidebar (a route map: genk10's Shoopuf map, the ships'
        /// maps) that box is 1.44 times narrower than the art, which <see cref="MapLayers.LayerToNdc"/> draws 512 px
        /// across the painting, so every name stood 300-400 px right of its mark (the owner, 2026-12-16). There x
        /// follows the art (<see cref="MapLayers.UiOverlayViewX"/>); y and every other surface are as before.
        ///
        /// Review of lane B435: the same holds for the Airship NavMap's corner label (hiku2100 Window 1, its HELP
        /// line), which stood 150 px right of its bar's caption at 1280x720: there x follows the bar, a layer lane
        /// B380 docks flush left above 16:9 (a label under TO x 150 is on a docked layer, as B380's census has
        /// them). The NavMap's framed windows (the list, the popups) are not borderless labels and keep lane B380's
        /// layout. Over the six whole-screen single layers (bjyt05, bsil00, znkd03..07) a label keeps the box too:
        /// they are uniform screens.
        /// </summary>
        internal static Vector2 AnchorBorderless(
            Vector2 view, Vector2 size, int x, int y, ushort anchor, float windowAspect, bool leftDocked = false)
        {
            var paint = PaintingRect(view, windowAspect);
            if (leftDocked && paint.x > 0f) paint.x = 0f;
            float hs = paint.height / 416f;
            float boxLeft = paint.x + (paint.width - 512f * hs) * 0.5f;
            bool right = anchor == 2 || anchor == 3, bottom = anchor == 1 || anchor == 3, centre = anchor == 4;
            float insetX = centre ? 0f : right ? -LabelInsetX : LabelInsetX;
            float insetY = centre ? 0f : bottom ? -LabelInsetY : LabelInsetY;
            // a whole-screen single layer is a uniform screen (lane B380 stretches it over ultrawide):
            // nothing to line up to
            float px = MapLayers.UiOverlayActive && !MapLayers.UiOverlayWholeScreen
                ? MapLayers.UiOverlayViewX(x + insetX, view.x, windowAspect, MapLayers.UiOverlayScaleX,
                    leftDocked && MapLayers.IsLeftDockedGroupLayer(x + insetX))
                : boxLeft + (x + insetX) * hs;
            float py = paint.y + (y + insetY) * hs;
            float left = centre ? px - size.x * 0.5f : right ? px - size.x : px;
            float top = centre ? py - size.y * 0.5f : bottom ? py - size.y : py;
            return new Vector2(
                Mathf.Clamp(left, 0f, Mathf.Max(0f, view.x - size.x)),
                Mathf.Clamp(top, 0f, Mathf.Max(0f, view.y - size.y)));
        }

        /// <summary>
        /// Lane B47: maps a TO message window's placed rectangle (<c>g_Windows[i] +0x28..+0x34</c>, in the game's
        /// 512x416 PS2 UI coordinates) into <paramref name="view"/>, aligning the corner or centre chosen by
        /// <paramref name="anchor"/> (0 top-left, 1 bottom-left, 2 top-right, 3 bottom-right, 4 centre). Used for
        /// battle message windows (<c>TODrawAMES*</c>), which never write to <c>g_AtelMsgWindows</c>.
        /// </summary>
        public static Vector2 AnchorFrame(
            Vector2 view, Vector2 size, float x0, float y0, float x1, float y1, ushort anchor)
        {
            float sx = view.x / 512f, sy = view.y / 416f;
            float left, top;
            switch (anchor)
            {
                case 1: left = x0 * sx; top = y1 * sy - size.y; break;
                case 2: left = x1 * sx - size.x; top = y0 * sy; break;
                case 3: left = x1 * sx - size.x; top = y1 * sy - size.y; break;
                case 4:
                    left = (x0 + x1) * 0.5f * sx - size.x * 0.5f;
                    top = (y0 + y1) * 0.5f * sy - size.y * 0.5f;
                    break;
                default: left = x0 * sx; top = y0 * sy; break;
            }
            return new Vector2(
                Mathf.Clamp(left, 8, Mathf.Max(8, view.x - size.x - 8)),
                Mathf.Clamp(top, 8, Mathf.Max(8, view.y - size.y - 8)));
        }

        /// <summary>Lane B361: corner/edge margin for key-hint blocks (matches .intro-skip-hint's 28 pt).</summary>
        internal const float KeyHintMargin = 28f;

        /// <summary>
        /// Lane B361: places a key-hint block inside <paramref name="view"/> with a clean margin
        /// (<see cref="KeyHintMargin"/>) from every edge. Bottom-right hints
        /// (<c>x &gt;= 320 &amp;&amp; y &gt;= 300</c>, such as Baaj's swim hint at <c>(400, 400)</c> and Salvage
        /// Ship's dive hint) anchor bottom-right in <paramref name="view"/> so they keep a tidy corner margin at
        /// 16:9, 21:9 and 4:3 and at every Interface scale; other hints keep their game anchor clamped by
        /// <see cref="KeyHintMargin"/>.
        /// </summary>
        internal static Vector2 AnchorKeyHint(
            Vector2 view, Vector2 size, int x, int y, ushort anchor, float windowAspect, bool borderless,
            bool leftDocked = false)
        {
            float mX = Mathf.Min(KeyHintMargin, Mathf.Max(0f, (view.x - size.x) * 0.5f));
            float mY = Mathf.Min(KeyHintMargin, Mathf.Max(0f, (view.y - size.y) * 0.5f));
            float maxX = Mathf.Max(mX, view.x - size.x - mX);
            float maxY = Mathf.Max(mY, view.y - size.y - mY);
            if (x >= 320 && y >= 300)
                return new Vector2(maxX, maxY);
            var raw = borderless
                ? AnchorBorderless(view, size, x, y, anchor, windowAspect, leftDocked)
                : Anchor(view, size, x, y);
            return new Vector2(Mathf.Clamp(raw.x, mX, maxX), Mathf.Clamp(raw.y, mY, maxY));
        }

        internal const float EdgeMargin = 8f;
        internal const float PartyClearanceGap = 12f;
        private const float DefaultMinWidth = 280f;

        /// <summary>
        /// Keeps a battle message window placed by <see cref="AnchorFrame"/> clear of a bottom-right obstacle (FFXU's
        /// battle party panel, <c>#battle-party</c>). Leaves the window at its game-placed position when it does not
        /// overlap the obstacle vertically or already fits to its left (e.g. wide aspects); otherwise insets its right
        /// edge to <c>obstacle.xMin - gap</c> and reports <paramref name="maxWidth"/> so wider text wraps inside
        /// <c>[EdgeMargin, obstacle.xMin - gap]</c> without spilling onto the obstacle.
        /// </summary>
        internal static Vector2 ClearObstacle(
            Vector2 view, Vector2 size, Vector2 at, Rect obstacle, out float maxWidth, float gap = PartyClearanceGap)
        {
            maxWidth = float.PositiveInfinity;
            if (obstacle.width <= 0 || obstacle.height <= 0) return at;
            if (at.y + size.y <= obstacle.yMin || at.y >= obstacle.yMax) return at;
            float rightLimit = obstacle.xMin - gap;
            float room = rightLimit - EdgeMargin;
            if (room < 120f) return at;
            maxWidth = room;
            if (at.x + size.x > rightLimit)
            {
                float width = Mathf.Min(size.x, room);
                at.x = Mathf.Clamp(rightLimit - width, EdgeMargin, Mathf.Max(EdgeMargin, view.x - width - EdgeMargin));
            }
            return at;
        }

        /// <summary>
        /// Lane B282: keeps a subtitle clear of a bottom-left obstacle (such as <see cref="SkipFmvButton"/>).
        /// Leaves the window untouched when it does not overlap vertically or already clears the obstacle's right
        /// edge; otherwise insets its left edge to <c>obstacle.xMax + gap</c> and reports <paramref name="maxWidth"/>.
        /// </summary>
        internal static Vector2 ClearLeftObstacle(
            Vector2 view, Vector2 size, Vector2 at, Rect obstacle, out float maxWidth, float gap = PartyClearanceGap)
        {
            maxWidth = float.PositiveInfinity;
            if (obstacle.width <= 0 || obstacle.height <= 0) return at;
            if (at.y + size.y <= obstacle.yMin || at.y >= obstacle.yMax) return at;
            float leftLimit = obstacle.xMax + gap;
            float room = view.x - EdgeMargin - leftLimit;
            if (room < 120f) return at;
            if (at.x < leftLimit)
            {
                maxWidth = room;
                float width = Mathf.Min(size.x, room);
                at.x = Mathf.Clamp(leftLimit, EdgeMargin, Mathf.Max(EdgeMargin, view.x - width - EdgeMargin));
            }
            return at;
        }

        /// <summary>
        /// Lane B154: a field window the script placed by one of its corners (<c>Native_MsgSetPos</c>'s anchor, the
        /// window's <c>+0x1c</c>, 0 top-left, 1 bottom-left, 2 top-right, 3 bottom-right; 4 and others the centre
        /// rule of <see cref="Anchor"/>) is put with that corner on the script's point, as
        /// <c>TOSetMessageWindowPosition</c> does on the 512x416 screen. The blitzball match places its player names
        /// with their bottom-right corner just left of each stat row and its choice window by the top-left corner; the
        /// centre rule put the names over the rows. Anchor 4 (all ordinary dialogue) is left as it was.
        /// </summary>
        public static Vector2 AnchorCorner(Vector2 view, Vector2 size, int x, int y, int anchor)
        {
            float sx = view.x / 512f, sy = view.y / 416f;
            float px = x * sx, py = y * sy;
            float left = anchor == 2 || anchor == 3 ? px - size.x : px;
            float top = anchor == 1 || anchor == 3 ? py - size.y : py;
            return new Vector2(
                Mathf.Clamp(left, EdgeMargin, Mathf.Max(EdgeMargin, view.x - size.x - EdgeMargin)),
                Mathf.Clamp(top, EdgeMargin, Mathf.Max(EdgeMargin, view.y - size.y - EdgeMargin)));
        }

        /// <summary>
        /// Lane B154: places a blitzball field window by its script anchor (<c>TOSetMessageWindowPosition</c> on the
        /// 512x416 screen): 0 top-left, 1 bottom-left, 2 top-right, 3 bottom-right (<see cref="AnchorCorner"/>), 4
        /// centre. Unknown anchors fall back to <see cref="Anchor"/>.
        /// </summary>
        public static Vector2 AnchorPoint(Vector2 view, Vector2 size, int x, int y, int anchor)
        {
            if (!IsBlitzAnchor(anchor)) return Anchor(view, size, x, y);
            // the game's 512x416 screen maps onto the centred 16:9 frame its 2D layer (the stat strips) is drawn in
            // (Ui2dOverlay.Projection), not onto the whole view: names stay beside their rows at 4:3 and 21:9
            var frame = DesignFrame(view);
            float px = frame.x + x * frame.width / 512f, py = frame.y + y * frame.height / 416f;
            float left = anchor == 4 ? px - size.x * 0.5f : anchor == 2 || anchor == 3 ? px - size.x : px;
            float top = anchor == 4 ? py - size.y * 0.5f : anchor == 1 || anchor == 3 ? py - size.y : py;
            return new Vector2(
                Mathf.Clamp(left, EdgeMargin, Mathf.Max(EdgeMargin, view.x - size.x - EdgeMargin)),
                Mathf.Clamp(top, EdgeMargin, Mathf.Max(EdgeMargin, view.y - size.y - EdgeMargin)));
        }

        /// <summary>
        /// The centred 16:9 frame inside <paramref name="view"/> that the game's 2D layer fills (pillarboxed when
        /// wider,
        /// letterboxed when narrower), as <c>Ui2dOverlay.Projection</c> draws it.
        /// </summary>
        public static Rect DesignFrame(Vector2 view)
        {
            const float design = 16f / 9f;
            if (view.y <= 0 || view.x <= 0) return new Rect(Vector2.zero, view);
            float aspect = view.x / view.y;
            if (aspect >= design)
            {
                float w = view.y * design;
                return new Rect((view.x - w) * 0.5f, 0, w, view.y);
            }
            float h = view.x / design;
            return new Rect(0, (view.y - h) * 0.5f, view.x, h);
        }

        /// <summary>
        /// Lane B154: the move <see cref="Separate"/> asks of a bare window placed at <paramref name="placedTop"/>,
        /// as a
        /// shift kept across re-anchoring (NaN: none). The window's top is then its anchored top plus this.
        /// </summary>
        internal static float SeparationShift(float placedTop, float top) =>
            float.IsNaN(top) || !float.IsFinite(placedTop) || Mathf.Abs(top - placedTop) < 0.05f
                ? float.NaN : top - placedTop;

        /// <summary>
        /// Whether a field window's anchor is a corner (<see cref="AnchorCorner"/>), not the centre rule.
        /// </summary>
        internal static bool IsCornerAnchor(int anchor) => anchor >= 0 && anchor <= 3;

        /// <summary>Whether a blitzball field window's anchor is placed by <see cref="AnchorPoint"/> (0..4).</summary>
        internal static bool IsBlitzAnchor(int anchor) => anchor >= 0 && anchor <= 4;

        /// <summary>
        /// Lane B154: a window the game draws without a plate. The script's <c>MsgSetStyle(window, style)</c> byte (the
        /// Atel window's <c>+0x20</c>) becomes the TO window's kind at <c>MsgOpen</c> (<c>TOSetWindowKind</c>), and
        /// kinds
        /// 1 and 2 draw through <c>yiWindowDrawPop</c>, which only sets a scissor: no plate, just the text. The
        /// blitzball names and encounter log, the examine prompts and the movie subtitles are such windows; drawn in a
        /// box they covered the game's stat strips. Outside battle, a window of these kinds with no choice rows is
        /// drawn
        /// as bare outlined text (rows keep their panel: they are what the player picks from).
        /// Lane B184: in battle too. The battle subtitles (the tutorial's lines, the bosses' talk; <c>win=0 kind=1</c>)
        /// are the same plateless windows, and a dark plate behind them was the look the owner asked to drop; they keep
        /// B47's place (the TO rectangle) and only lose the plate. <paramref name="battle"/> stays for the callers.
        /// </summary>
        internal static bool IsBare(bool battle, FFXU.Interop.MessageWindowFrame frame, int options) =>
            frame.Known && (frame.Kind == 1 || frame.Kind == 2) && options == 0;

        /// <summary>
        /// Lane B282: whether a message window counts as a subtitle for Settings › Interface › "Subtitle size":
        /// plateless bare text (<see cref="IsBare"/>) excluding 2D-aligned blitzball stat-row names/pitched logs and
        /// route-map borderless labels (which stay pinned to 2D paintings unless a movie is playing).
        /// </summary>
        internal static bool IsSubtitleWindow(
            bool bare, bool pitched, bool blitz, int pointAnchor, bool borderless, bool movie = false) =>
            bare && !pitched && !(blitz && IsCornerAnchor(pointAnchor)) && (movie || !borderless);

        /// <summary>
        /// Lane B184: Settings › Interface › "Subtitle background" (<see cref="UserSettings.SubtitleBackground"/>,
        /// off by
        /// default; <c>--subtitle-background=on|off</c> for one run). The owner (2026-12-09): "The dialog subtitles and
        /// similar messages look bad with the black behind them. They should just use a clear semibold font".
        /// </summary>
        internal static bool SubtitleBackground =>
            SubtitleBackgroundArg ?? UserSettings.Current.SubtitleBackground;

        /// <summary>
        /// Lane B184: the command line's <c>--subtitle-background</c>, read once (null: the setting).
        /// </summary>
        internal static readonly bool? SubtitleBackgroundArg = ParseSwitch(GameSettings.Arg("subtitle-background"));

        /// <summary>Lane B184: on/off/true/false (any case); null for anything else.</summary>
        internal static bool? ParseSwitch(string value) => value?.Trim().ToLowerInvariant() switch
        {
            "on" or "true" or "1" or "yes" => true,
            "off" or "false" or "0" or "no" => false,
            _ => null,
        };

        /// <summary>
        /// Lane B154: whether bare lines get their soft band. Lane B184: only when the player asks for it (Settings ›
        /// Interface › "Subtitle background", off by default). Lane B216: the setting is the whole rule, in both looks
        /// (Classic never had the band before).
        /// </summary>
        internal static bool BandRule(bool setting) => setting;

        /// <summary>
        /// Lane B200: whether a line is drawn in the heavy style (Lato Bold, a dark stroke outside the glyph only, no
        /// shadow): every bare line (subtitles, prompts, names, battle lines), with or without the band. Lane B216: in
        /// both looks (Classic kept B184's semibold, outlined and shadowed text before).
        /// </summary>
        internal static bool HeavyStyle(bool bare) => bare;

        /// <summary>
        /// Review of lane B200: strips <c>&lt;mark...&gt;</c> and <c>&lt;/mark&gt;</c> tags for the heavy stroke layer
        /// so a marked highlight is drawn once on the fill layer rather than outlined into an opaque slab on the stroke
        /// layer (a digit cursor's, lane B47; lane B403's key runs carry no mark: their badge is an element behind the
        /// text). Returns <paramref name="text"/> unchanged (no allocation) when it has no mark tag.
        /// </summary>
        internal static string StripMarks(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf("<mark", StringComparison.Ordinal) < 0) return text;
            var sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '<')
                {
                    if (i + 5 <= text.Length && string.Compare(text, i, "<mark", 0, 5, StringComparison.Ordinal) == 0
                        && (i + 5 == text.Length || text[i + 5] == '=' || text[i + 5] == '>' || text[i + 5] == ' '))
                    {
                        int close = text.IndexOf('>', i + 5);
                        if (close >= 0) { i = close + 1; continue; }
                    }
                    else if (i + 7 <= text.Length
                        && string.Compare(text, i, "</mark>", 0, 7, StringComparison.Ordinal) == 0)
                    {
                        i += 7;
                        continue;
                    }
                }
                sb.Append(text[i++]);
            }
            return sb.ToString();
        }

        internal static Func<bool> BandWanted = () => BandRule(SubtitleBackground);

        private static Texture2D? _bandTexture;

        /// <summary>
        /// The band's shade: black whose alpha falls off smoothly from the middle to nothing at every edge (a
        /// smoothstep in x and y), so it has no visible edge at any size. Built once, 64x64, no mips; drawn 9-sliced
        /// (<see cref="BandFeather"/> texels a side) so the fall-off keeps its size on any length of line.
        /// </summary>
        internal static Texture2D BandTexture()
        {
            if (_bandTexture != null) return _bandTexture;
            const int W = BandTextureSize, H = BandTextureSize;
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "ffxu-bare-band",
            };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    px[y * W + x] = new Color32(0, 0, 0,
                        (byte)Mathf.RoundToInt(255f * BandBlendAlpha((x + 0.5f) / W, (y + 0.5f) / H)));
            t.SetPixels32(px);
            t.Apply(false, true);
            _bandTexture = t;
            return t;
        }

        /// <summary>The band's opacity at (u, v) in 0..1: 1 across the middle, easing to 0 at the edges.</summary>
        internal static float BandAlpha(float u, float v)
        {
            static float Edge(float t, float feather)
            {
                float d = Mathf.Min(t, 1 - t) / feather;
                d = Mathf.Clamp01(d);
                return d * d * (3 - 2 * d);
            }
            const float f = (float)BandFeather / BandTextureSize;
            return Edge(u, f) * Edge(v, f);
        }

        /// <summary>The band texture's side, in texels.</summary>
        internal const int BandTextureSize = 64;

        /// <summary>
        /// Lane B154: the band's fall-off at each side, in texels of the texture and (9-sliced) in UI points on screen.
        /// It was a share of the band (14% of its width), so on a long line it reached ~50 px into the last words over
        /// bright snow (Gagazet 2.51:1 there). Held under the band's reach past the text (<see cref="BandOutsetX"/>,
        /// <see cref="BandOutsetY"/>), every glyph sits on the full shade.
        /// </summary>
        internal const int BandFeather = 28;

        /// <summary>How far the band reaches past the text box, in UI points, left/right and top/bottom.</summary>
        internal const float BandOutsetX = 40f, BandOutsetY = 32f;

        /// <summary>
        /// How much the band darkens at its middle, as a multiply on the picture's sRGB values (0.72: 28% left).
        /// </summary>
        internal const float BandPeak = 0.72f;

        /// <summary>
        /// The texture's alpha at (u, v). The project draws in linear colour, so a plain alpha a keeps 1 - a of the
        /// background's linear light; the band is meant to keep (1 - peak * shape) of its sRGB value, which is
        /// (1 - peak * shape)^2.2 of its linear light. At the middle that is 94% opacity, not 72%.
        /// </summary>
        internal static float BandBlendAlpha(float u, float v)
        {
            float keep = 1f - BandPeak * BandAlpha(u, v);
            return 1f - Mathf.Pow(keep, 2.2f);
        }

        /// <summary>
        /// Lane B154: bare windows (<see cref="IsBare"/>) shown together are kept from overlapping: the blitzball names
        /// sit one per stat row and the text is taller than the game's. Sorted by top, each that overlaps the one above
        /// moves down below it (or above it, when that would leave the view). Returns the new tops in the input order.
        /// Asked on every frame that shows two of them together, so the order by top is put in place here, box by
        /// box: a sort by comparison takes the boxes into a closure, which C# makes on every call (lane B378).
        /// </summary>
        internal static float[] Separate(IReadOnlyList<Rect> boxes, float viewHeight, float gap = 2f)
        {
            var tops = new float[boxes.Count];
            var order = new int[boxes.Count];
            for (int i = 0; i < boxes.Count; i++) { tops[i] = boxes[i].y; order[i] = i; }
            // each box goes among the ones before it, by top; boxes of one top keep the order they came in
            for (int i = 1; i < order.Length; i++)
            {
                int at = order[i], k = i - 1;
                while (k >= 0 && boxes[order[k]].y.CompareTo(boxes[at].y) > 0) { order[k + 1] = order[k]; k--; }
                order[k + 1] = at;
            }
            for (int k = 1; k < order.Length; k++)
            {
                var b = boxes[order[k]];
                for (int j = 0; j < k; j++)
                {
                    var a = boxes[order[j]];
                    float aTop = tops[order[j]];
                    bool across = b.x < a.xMax && a.x < b.xMax;
                    float bTop = tops[order[k]];
                    if (!across || bTop >= aTop + a.height + gap || aTop >= bTop + b.height + gap) continue;
                    float below = aTop + a.height + gap;
                    tops[order[k]] = below + b.height <= viewHeight - EdgeMargin
                        ? below : Mathf.Max(EdgeMargin, aTop - gap - b.height);
                }
            }
            return tops;
        }

        /// <summary>
        /// Lane B154: text with nothing to read (only spaces, full-width spaces and line breaks). The blitzball match's
        /// encounter log (window 6) opens with five full-width-space lines before any event is written into it; drawn,
        /// it was an empty dark box over the pool.
        /// </summary>
        internal static bool IsBlank(string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            foreach (char c in text)
                if (!char.IsWhiteSpace(c) && c != '　') return false;
            return true;
        }

        /// <summary>
        /// Lane B180: whether a hover moves the game's cursor in event <paramref name="ev"/>. Not in a blitzball match
        /// (lane B154: its play menu runs on a timer and a pointer resting over it would pick); in the team menus
        /// (<c>bltz0200</c>: no clock) it does, so the pointer marks the row it is on as keys and pad do.
        /// </summary>
        internal static bool HoverPicks(string ev) =>
            !IsBlitzEvent(ev) || ev.IndexOf("bltz0200", StringComparison.Ordinal) >= 0;

        /// <summary>Lane B154: a blitzball event (<c>bl/bltz*</c>: the matches, the tutorial, the results).</summary>
        internal static bool IsBlitzEvent(string ev) =>
            ev != null && ev.IndexOf("bltz", StringComparison.Ordinal) >= 0;

        /// <summary>
        /// Lane B154: one pick per opening of a game choice window. A confirm sent for it latches the list until the
        /// game opens the window again (it left the open state, or opened with other text), so a second click can't
        /// land
        /// in the next window the game opens in the same place before this one is seen to close. A confirm the game
        /// didn't take (sent while the window was still opening) re-arms the list after <see cref="LatchUpdates"/>.
        /// </summary>
        internal struct OnePick
        {
            /// <summary>
            /// Updates a confirmed window may stay open before its rows drive the game again (1.5 s).
            /// </summary>
            internal const uint LatchUpdates = 45;
            private int _confirmsAtOpen;
            private string _openText;
            private uint _latchedAt;
            private bool _latching;
            /// <summary>
            /// Advances on each distinct opening of the window so <see cref="MenuList"/> drops any stale row intent.
            /// </summary>
            internal int Opening { get; private set; }

            internal bool Armed(int confirms) => confirms == _confirmsAtOpen;

            internal void Reset(int confirms)
            {
                if (_openText != null || _latching || _confirmsAtOpen != confirms) Opening++;
                _confirmsAtOpen = confirms;
                _openText = null;
                _latching = false;
            }

            internal void Track(int state, string text, uint update, int confirms)
            {
                if (state != 2 || !string.Equals(text, _openText, StringComparison.Ordinal))
                {
                    if (_openText != null || state == 2) Opening++;
                    _confirmsAtOpen = confirms;
                    _openText = state == 2 ? text : null;
                    _latching = false;
                    return;
                }
                if (confirms == _confirmsAtOpen) return;
                if (!_latching) { _latching = true; _latchedAt = update; }
                else if (unchecked(update - _latchedAt) > LatchUpdates)
                {
                    _confirmsAtOpen = confirms;
                    _latching = false;
                }
            }
        }

        internal enum FramePlace { Point, Rect, Keep }

        /// <summary>
        /// Lane B47: where a window goes this update. Outside battle (or with <c>--old-message-place</c>) always at the
        /// script's point (<see cref="Anchor"/>). In battle at the game's TO rectangle when this update's frame has one
        /// (<see cref="FFXU.Interop.MessageWindowFrame.HasRect"/>: the TO record is in use now, so a rect left from an
        /// earlier window at the same index is never read); a closing window (state 3) that has lost its frame keeps
        /// the place it had, so it does not jump to the top left while it fades; otherwise at the point.
        /// </summary>
        internal static FramePlace FramePlacement(bool battle, FFXU.Interop.MessageWindowFrame frame, int state) =>
            !battle ? FramePlace.Point
            : frame.HasRect ? FramePlace.Rect
            : state == 3 ? FramePlace.Keep
            : FramePlace.Point;

        private readonly FFXU.Interop.MessageWindows _frames = new();
        /// <summary>
        /// <c>--message-fade=step</c>: the windows drawn as before lane B29 (full when open, 0.65 while the game opens
        /// or closes them, gone at once), for the before-and-after clips.
        /// </summary>
        private static readonly bool OldStep = GameSettings.Arg("message-fade") == "step";
        /// <summary>
        /// <c>--old-message-place</c>: ignore the TO window rectangle in battle (before lane B47), for comparison runs.
        /// </summary>
        private static readonly bool OldPlace = GameSettings.Flag("old-message-place");
        /// <summary>
        /// Lane B184: <c>--old-battle-subtitle</c>: battle subtitles in the plate again (before lane B184), for before
        /// and
        /// after pictures from one build.
        /// </summary>
        private static readonly bool OldBattlePlate = GameSettings.Flag("old-battle-subtitle");
        private static bool BareHere(bool battle, FFXU.Interop.MessageWindowFrame frame, int options) =>
            !(OldBattlePlate && battle) && IsBare(battle, frame, options);
        /// <summary>Lane B498: the default style, Badge, for new settings and out-of-range values.</summary>
        internal const int SubtitleNameStyleDefault = 1;
        internal static readonly string[] SubtitleNameStyles = { "Tinted", "Badge", "Gold", "Legacy" };
        internal static int SubtitleNameStyle(int value) => value is >= 0 and < 4 ? value : SubtitleNameStyleDefault;
        /// <summary>A run-only <c>--subtitle-name-style=Tinted|Badge|Gold|Legacy</c> (or 0-3), never saved: lets a
        /// hidden run (fresh settings) show each style; -1 when absent or unknown.</summary>
        internal static int ParseSubtitleNameStyle(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return -1;
            string v = value!.Trim();
            for (int i = 0; i < SubtitleNameStyles.Length; i++)
                if (string.Equals(v, SubtitleNameStyles[i], StringComparison.OrdinalIgnoreCase)) return i;
            return int.TryParse(v, out int n) && n >= 0 && n < SubtitleNameStyles.Length ? n : -1;
        }
        private static readonly int SubtitleNameStyleArg =
            ParseSubtitleNameStyle(GameSettings.Arg("subtitle-name-style"));

        /// <summary>
        /// Lane B274: the core's mark (<c>{08:53}</c>, native <c>SPEAKER_MARK</c>) at the end of a message's first
        /// line: the game's own text names who speaks there (a name macro, or a name of its name dictionaries).
        /// </summary>
        internal const string SpeakerMark = "{08:53}";

        /// <summary>
        /// Lane B274: <paramref name="text"/> without its rich-text tags (a name drawn in its game colour).
        /// </summary>
        internal static string StripTags(string text)
        {
            if (text.IndexOf('<') < 0) return text;
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '<')
                {
                    int close = text.IndexOf('>', i + 1);
                    if (close > i) { i = close; continue; }
                }
                sb.Append(text[i]);
            }
            return sb.ToString();
        }

        /// <summary>Lane B274: whether decoded game text carries <see cref="SpeakerMark"/> on its first line.</summary>
        internal static bool HasSpeakerMark(string decoded)
        {
            if (string.IsNullOrEmpty(decoded)) return false;
            int at = decoded.IndexOf(SpeakerMark, StringComparison.Ordinal);
            if (at < 0) return false;
            int br = decoded.IndexOf('\n');
            return br < 0 || at < br;
        }

        /// <summary>
        /// Lane B337: whether a message window may split a speaker line from its body. Any plateless style-1 window
        /// (not only Window 0: 34 rooms open cutscene dialogue on Windows 1 and 2, e.g. mtgz02) that is not a choice,
        /// pitched log, or corner-anchored blitzball stat tag. Live native windows follow the core's
        /// <see cref="SpeakerMark"/> exclusively so kind 0/1 windows never split via party-name text lookup.
        /// </summary>
        internal static bool IsSpeakerEligible(
            bool bare, FFXU.Interop.MessageWindowFrame frame, bool blitz, int choice, int optionFlags, bool pitched,
            bool marked = true, bool liveNative = false) =>
            bare && frame.Kind == 1 && !(blitz && IsCornerAnchor(frame.Anchor))
            && choice < 0 && optionFlags == 0 && !pitched && (!liveNative || marked);

        // The snapshot already expands character-name macros. A newline alone is not a name marker. Lane B274/B337: the
        // first line is the speaker when the core marked it (g_MsgWindows[i] + 8 kind 2/3, or fallback macro/name),
        // whoever it is; without the mark, only a plain first line equal to a saved party name is.
        internal static (string Speaker, string Body) SubtitleParts(string body, bool subtitle, int style,
            Snapshot snap, UiText text, bool marked = false)
        {
            if (!subtitle || SubtitleNameStyle(style) == 3) return ("", body);
            int br = body.IndexOf('\n');
            if (br <= 0) return ("", body);
            if (body.AsSpan(br + 1).Trim().IsEmpty) return ("", body);
            if (marked)
            {
                string name = StripTags(body.Substring(0, br)).Trim();
                return name.Length == 0 ? ("", body) : (name, body.Substring(br + 1));
            }
            if (!snap.Save.Valid) return ("", body);
            var prefix = body.AsSpan(0, br).Trim();
            if (prefix.IsEmpty || prefix.IndexOf('<') >= 0) return ("", body);
            var members = snap.Save.Members;
            for (int i = 0; i < members.Count; i++)
            {
                var raw = members[i].Name;
                if (raw.Length == 0) continue;
                string name = text.Raw(raw);
                if (prefix.SequenceEqual(name.AsSpan())) return (name, body.Substring(br + 1));
            }
            return ("", body);
        }

        private double _lastRender = -1;

        internal void Render(Snapshot snap, UiText text, uint hidden = 0)
        {
            Body = "";
            Choices = null;
            bool title = false;
            // lane B29: the game's own open and close progress of each window, at this update
            bool frames = text.Game != null && text.Game.ReadMessageWindows(snap.Update, _frames);
            double now = Time.realtimeSinceStartupAsDouble;
            double update = _lastRender < 0 ? 1.0 / 30 : Math.Clamp(now - _lastRender, 1.0 / 240, 0.25);
            _lastRender = now;
            foreach (var w in _windows.Values) w.Seen = false;
            foreach (var m in snap.Messages)
            {
                if (m.State == 0) continue;
                // Lane B16: a chest's "Obtained X!" window the pickup toasts replace (closed by the core) is never
                // drawn.
                if (m.Window < 32 && (hidden & (1u << m.Window)) != 0)
                {
                    if (_windows.TryGetValue(m.Window, out var gone)) gone.HideNow();
                    continue;
                }
                // test20's window 2 supplies the cursor; the visible labels are baked into the map art.
                if (snap.World.Map == 0x17 && m.Window == 2 && (m.Mode & 2) != 0 && m.Choice >= 0)
                {
                    title = true;
                    _titleRows.Present(snap.World.Language == 0 ? TitleJapanese : TitleEnglish, m.Choice, m.Window);
                    continue;
                }
                var decoded = text.Message(snap, m);
                if (decoded.Length == 0) continue;
                // Lane B248: a page that is blank while another follows stays up (an empty box with the mark), as the
                // game keeps it: it must not fade out and in again between two pages of one message.
                bool more = HasMorePages(decoded);
                // Lane B154: nothing to read (a log window opened before its first line): not an empty box. Choices
                // always draw (their rows are what the player picks from).
                if ((m.Flags >> 8) == 0 && !more && IsBlank(Clean(decoded))) continue;
                if (!_windows.TryGetValue(m.Window, out var w))
                {
                    _windows[m.Window] = w = new Window(_root, _ui, m.Window, _partyRect, _skipFmvRect);
                    w.SyncOwnerHide(); // lane B463b: a hold placed before the window was made
                }
                w.Seen = true;
                var view = _root.layout.size;
                bool viewKnown = view.x > 0 && view.y > 0 && float.IsFinite(view.x + view.y);
                // review of lane B250: a route-map label's pen columns at the game's type-1 scale (H/416 a TO unit,
                // TOWideWindowX), the scale its window's point is placed at, not the 16:9 frame's 512 columns
                var pen = viewKnown ? PenScale(view) : ReferencePenScale;
                if (viewKnown && !OldPlace && !IsBlitzEvent(snap.World.Event)
                    && m.Window < FFXU.Interop.MessageWindows.Count
                    && frames && IsBorderlessLabel(snap.World.Battle, m.Window, _frames.Frames[m.Window], 0))
                    pen = LabelPenScale(view, CurrentWindowAspect());
                var layout = Layout(decoded, m.Flags >> 8, m.Choice, pen);
                w.PenReach = PenReach(decoded);
                var frame = frames && m.Window < FFXU.Interop.MessageWindows.Count ? _frames.Frames[m.Window] : default;
                bool blitz = IsBlitzEvent(snap.World.Event);
                // Only the main plateless speech window (not prompts, choices or floating map labels).
                bool bare = !OldPlace && BareHere(snap.World.Battle, frame, layout.Options.Length);
                bool marked = HasSpeakerMark(decoded);
                // Lane B167/B337: a blitzball window of several lines at the game's line pitch, beside the game's own
                // rows; centred blitzball announcer/farewell subtitles are not aligned to 2D rows.
                int shownRowCount = layout.Lines != null ? layout.Lines.Text.Length : layout.Options.Length;
                bool blitzSubtitle = blitz && IsBlitzCentredSubtitle(
                    m.Window, bare, frame, m.Choice, m.Flags >> 8, shownRowCount, marked);
                bool pitched = !OldPlace && !snap.World.Battle && frame.Known && !blitzSubtitle
                    && UsesGamePitch(blitz, layout.Body, shownRowCount);
                int nameStyle = SubtitleNameStyleArg >= 0 ? SubtitleNameStyleArg
                    : SubtitleNameStyle(UserSettings.Current.SubtitleNameStyle);
                var parts = w.GetSubtitleParts(layout.Body,
                    IsSpeakerEligible(bare, frame, blitz, m.Choice, m.Flags >> 8, pitched, marked, liveNative: frames),
                    nameStyle, snap, text, marked);
                w.SetSpeaker(parts.Speaker, nameStyle);
                var pitchView = viewKnown ? view : new Vector2(1280, 720);
                w.SetGamePitch(pitched ? GameLinePitch(pitchView) : float.NaN, LineCount(layout.Body),
                    GameVerticalPadding(frame.Kind, pitchView,
                        BareHere(snap.World.Battle, frame, layout.Options.Length)));
                w.SetBodyText(w.Pitched ? w.PitchTag + parts.Body : parts.Body);
                // Lane B361: a text that only names keys is a block of key badges, not marked-up letters
                bool keyHint = w.SetKeyHint(layout.Options.Length == 0 ? decoded : null, ButtonGlyphs.Version);
                Ui.Show(w.BodyWrap, parts.Body.Length != 0 && !keyHint);
                Ui.Show(w.Rows.Root, layout.Options.Length > 0);
                w.Options = layout.Options;
                w.LaidBody = layout.Body;
                w.ShownLines = layout.Lines;
                // Lane B154: in a blitzball match a hover never moves the game's cursor (the play menu runs on a
                // timer and a pointer resting over it would pick); a click still walks the cursor and confirms.
                w.State = m.State;
                w.TrackOpening(m.State, decoded, snap.Update);
                w.Rows.HoverSelects = HoverPicks(snap.World.Event);
                var cells = blitz ? RowCells(decoded, m.Flags >> 8) : null;
                w.PresentRows(layout.Options, layout.Cursor, layout.Lines, cells,
                    viewKnown ? PenScale(view) : ReferencePenScale);
                w.AlignBody(BodyAtRowText(w.Pitched, layout.Options.Length, cells != null));
                w.CentrePitchedLines();
                Ui.Show(w.Panel, true);
                w.Openness = frame.Known ? frame.Openness : -1;
                w.Fade.Update(m.State, w.Openness, update);
                w.Draw();
                w.X = m.X; w.Y = m.Y;
                // Lane B154: in blitzball events, honour the script's anchor (0..4) on the 512x416 screen;
                // outside blitzball keep the existing Anchor placement so shared windows never move.
                w.PointAnchor = !OldPlace && !snap.World.Battle && blitz && frame.Known && IsBlitzAnchor(frame.Anchor)
                    ? frame.Anchor : -1;
                // Lane B154: no plate where the game draws none (its window kind), in every room
                w.SetBare(bare);
                w.SetMore(more);
                w.SyncBand();
                // Lane B164: outside blitzball, place borderless field labels (route-map place names on
                // swin02/slik00) inside the centred 16:9 painting rect so they stay aligned at 21:9.
                w.Borderless = !OldPlace && !blitz
                    && IsBorderlessLabel(snap.World.Battle, m.Window, frame, layout.Options.Length);
                bool movie = FFXU.Runtime.Media.MovieView.Instance is { IsActive: true };
                w.SetSubtitle(!keyHint && IsSubtitleWindow(bare, pitched, blitz, w.PointAnchor, w.Borderless, movie));
                var (subMult, subPx) = SubtitleScaleNow();
                _lastSubMult = subMult; _lastSubPx = subPx;
                w.SyncSubtitleScale(subMult, subPx);
                w.SyncKeyStyle();
                if (w.Borderless)
                {
                    w.UseFrameRect = false;
                    w.FrameAnchor = frame.Anchor;
                }
                else
                {
                    switch (FramePlacement(snap.World.Battle && !OldPlace, frame, m.State))
                    {
                        case FramePlace.Rect:
                            w.UseFrameRect = true;
                            w.FrameX0 = frame.RectX0; w.FrameY0 = frame.RectY0;
                            w.FrameX1 = frame.RectX1; w.FrameY1 = frame.RectY1;
                            w.FrameAnchor = frame.Anchor;
                            break;
                        case FramePlace.Point:
                            w.UseFrameRect = false;
                            break;
                    }
                }
                w.SyncTight();
                w.Place();
                w.SyncRuns();
                Body = layout.Body;
                if (layout.Options.Length > 0) Choices = w.Rows;
            }
            SeparateBare();
            Ui.Show(_title, title);
            if (!title) _titleRows.Present(Array.Empty<string>(), -1);
            if (_testLine != null) DrawTestLine(snap, text);
            foreach (var w in _windows.Values)
            {
                if (w.Seen || !w.Shown) continue;
                w.SetMore(false);
                // gone from the game: it fades out from where it is drawn, its rows no longer the game's to pick
                if (w.Openness != -2)
                {
                    w.Openness = -2;
                    w.ResetOpening();
                    w.Rows.GameRows = null;
                    w.Rows.AbsoluteCursor = -1;
                    w.Rows.Present(w.Options, -1, w.Scope);
                }
                w.State = 0;
                w.Fade.Update(0, -1, update);
                if (!w.Fade.Visible || OldStep) w.HideNow();
            }
        }

        private readonly List<Window> _bare = new();
        private readonly List<Rect> _bareBoxes = new();

        /// <summary>
        /// Lane B154: the shown bare windows moved apart (<see cref="Separate"/>); no work when fewer than two.
        /// </summary>
        private void SeparateBare()
        {
            _bare.Clear();
            foreach (var w in _windows.Values)
                if (w.Seen && w.Bare && w.Shown) _bare.Add(w);
            if (_bare.Count < 2)
            {
                foreach (var w in _bare) w.SetTop(float.NaN);
                return;
            }
            _bareBoxes.Clear();
            foreach (var w in _bare) _bareBoxes.Add(w.PlacedBox);
            float viewHeight = _root.layout.height;
            if (!float.IsFinite(viewHeight) || viewHeight <= 0) return;
            var tops = Separate(_bareBoxes, viewHeight);
            for (int i = 0; i < _bare.Count; i++) _bare[i].SetTop(tops[i]);
        }

        /// <summary>
        /// For the checks: a line drawn in a window of FFXU's own (id 15, which the game never uses) as the game's
        /// would
        /// be, through the same layout and markup, at a place on the PS2 screen; null hides it.
        /// </summary>
        /// <summary>
        /// Lane B587: <see cref="TryWindowRect"/> in panel coordinates (as <c>worldBound</c>), for a check that a hint
        /// elsewhere on the screen never covers a game window.
        /// </summary>
        internal bool TryWindowPanelRect(int id, out Rect rect)
        {
            if (!TryWindowRect(id, out var r)) { rect = default; return false; }
            rect = new Rect(r.position + _root.worldBound.position, r.size);
            return true;
        }

        /// <summary>
        /// Lane B389: returns the laid-out box of window <paramref name="id"/> in <c>_root</c> coordinates when shown,
        /// so overlays anchored to a game window (e.g. the Classic blitz tech footer under window 4) never overlap it.
        /// </summary>
        internal bool TryWindowRect(int id, out Rect rect)
        {
            if (_windows.TryGetValue(id, out var w) && w.Shown && w.Seen)
            {
                var r = w.PlacedBox;
                if (r.width > 1f && r.height > 1f && float.IsFinite(r.x + r.y + r.width + r.height))
                {
                    rect = r;
                    return true;
                }
            }
            rect = default;
            return false;
        }

        /// <summary>
        /// What FFXU draws for window <paramref name="id"/> (checks): "no" or the opacity and the first words.
        /// </summary>
        internal string DrawnForTest(int id)
        {
            if (!_windows.TryGetValue(id, out var w) || !w.Draws) return "no";
            string body = w.Body.text ?? "";
            if (w.PitchTag.Length > 0 && body.StartsWith(w.PitchTag, StringComparison.Ordinal))
                body = body.Substring(w.PitchTag.Length);
            body = body.Replace('\n', ' ');
            return $"{w.Fade.Opacity:F2} \"{(body.Length > 40 ? body.Substring(0, 40) : body)}\"";
        }

        /// <summary>
        /// Lane B180 (checks): the rows FFXU draws for window <paramref name="id"/>: "no", or the shown row count, the
        /// focused row, cells (a grid) and display-only lines (rows the game lists without a mark).
        /// </summary>
        internal string RowsForTest(int id)
        {
            if (!_windows.TryGetValue(id, out var w) || !w.Shown || !w.Rows.Shown) return "no";
            var r = w.Rows;
            return $"rows {r.ShownRows} cursor {r.Cursor} cells {(r.HasCells ? "yes" : "no")}"
                + $" lines {(r.GameRows != null ? "yes" : "no")}";
        }

        /// <summary>
        /// Lane B376 (the blitz menu tour and checks): the lines FFXU draws for window <paramref name="id"/> in a
        /// colour of their own, each "[row|colour|text]" in their drawn order (the row is the game's, "-" a line only
        /// shown; the colour is the line's colour tag): "no" when the window is not drawn, "none" when every line takes
        /// the default colour. With <paramref name="all"/>, every line that has text, its colour "-" in the default.
        /// </summary>
        internal string ColoursForTest(int id, bool all = false)
        {
            if (!_windows.TryGetValue(id, out var w) || !w.Shown) return "no";
            var text = new StringBuilder();
            void Line(string rich, int row)
            {
                if (string.IsNullOrEmpty(rich)) return;
                string plain = Words(rich);
                if (IsBlank(plain)) return;
                string colours = null;
                for (int at = rich.IndexOf("<color=", StringComparison.Ordinal); at >= 0;
                     at = rich.IndexOf("<color=", at + 7, StringComparison.Ordinal))
                {
                    int end = rich.IndexOf('>', at + 7);
                    string tag = end > at ? rich.Substring(at + 7, end - at - 7) : "";
                    if (tag.Length == 0 || colours != null && ("," + colours + ",").Contains("," + tag + ",")) continue;
                    colours = colours == null ? tag : colours + "," + tag;
                }
                if (colours == null && !all) return;
                text.Append(" [").Append(row < 0 ? "-" : row.ToString()).Append('|').Append(colours ?? "-")
                    .Append('|').Append(plain).Append(']');
            }
            foreach (var line in (w.LaidBody ?? "").Split('\n')) Line(line, -1);
            if (w.ShownLines != null)
                for (int i = 0; i < w.ShownLines.Text.Length; i++) Line(w.ShownLines.Text[i], w.ShownLines.Row[i]);
            else
                for (int i = 0; i < w.Options.Length; i++) Line(w.Options[i], i);
            return text.Length == 0 ? "none" : text.ToString();
        }

        /// <summary>
        /// A rich-text line without its tags (the markup escapes a literal "&lt;", so a tag is always a tag).
        /// </summary>
        private static string Words(string rich)
        {
            if (rich.IndexOf('<') < 0) return rich;
            var text = new StringBuilder(rich.Length);
            for (int i = 0; i < rich.Length; i++)
            {
                if (rich[i] != '<') { text.Append(rich[i]); continue; }
                int end = rich.IndexOf('>', i + 1);
                if (end < 0) { text.Append(rich, i, rich.Length - i); break; }
                i = end;
            }
            return text.ToString();
        }

        /// <param name="bare">Lane B154: drawn as the game's plateless subtitle style (with the band when Settings ›
        /// Interface › "Subtitle background" is on), for the contrast check on scenes where no line is spoken
        /// (developer
        /// saves open at a save sphere).</param>
        /// <summary>
        /// Lane B248, for tests: whether a window's text ends in a page break, and whether its mark is drawn.
        /// </summary>
        internal bool MoreWantedForTest(int window) => _windows.TryGetValue(window, out var w) && w.MoreWanted;
        internal bool MoreDrawnForTest(int window) => _windows.TryGetValue(window, out var w) && w.MoreDrawn;

        /// <summary>
        /// Lane B461 review / B492, for tests: fades window <paramref name="window"/>'s mark to the opacity of one
        /// shown for <paramref name="seconds"/>: the fade counts from when the mark showed (lane B492), not the clock.
        /// </summary>
        internal void FadeMoreForTest(int window, double seconds)
        {
            if (_windows.TryGetValue(window, out var w)) w.FadeMoreAt(seconds);
        }

        /// <summary>
        /// Lane B492, for tests: the texture window <paramref name="window"/>'s mark was baked into (null: none).
        /// </summary>
        internal Texture MoreTextureForTest(int window) =>
            _windows.TryGetValue(window, out var w) ? w.MoreTexture : null;

        /// <summary>
        /// Lane B492: the view's teardown (<see cref="Ui"/> calls it as it is destroyed): each window releases its
        /// baked next-page mark (<see cref="Window.RetireMore"/>). Harmless twice.
        /// </summary>
        internal void Dispose()
        {
            foreach (var w in _windows.Values) w.RetireMore();
        }

        /// <summary>
        /// Lane B461 review, for tests: the opacity the mark of window <paramref name="window"/> was last given.
        /// </summary>
        internal float MoreOpacityForTest(int window) => _windows.TryGetValue(window, out var w) ? w.MoreOpacity : 0f;

        /// <summary>
        /// Lane B461, for tests: the mark's texture size in device pixels and the room around its triangle; false
        /// while the window shows none.
        /// </summary>
        internal bool MoreSizeForTest(int window, out int width, out int height, out int pad)
        {
            width = height = pad = 0;
            if (!_windows.TryGetValue(window, out var w) || !w.MoreKeySet) return false;
            width = w.Look.Width;
            height = w.Look.Height;
            pad = w.Look.Pad;
            return true;
        }

        /// <summary>Lane B461, for tests: the test line at a subtitle size, as Settings > Interface sets one.</summary>
        internal void SubtitleScaleForTest(float mult, float pxPerPt)
        {
            if (!_windows.TryGetValue(15, out var w)) return;
            w.SyncSubtitleScale(mult, pxPerPt);
            w.SyncMore();
        }

        /// <summary>
        /// Lane B361, for tests and the swim-hint self-test: window <paramref name="id"/>'s key badges and the
        /// labels of its words (one per line) while it is drawn as a key hint (<see cref="Window.SetKeyHint"/>).
        /// </summary>
        internal bool KeyHintForTest(int id, out Label[] badges, out Label[] words)
        {
            badges = null;
            words = null;
            return _windows.TryGetValue(id, out var w) && w.Shown && w.KeyHint(out badges, out words);
        }

        internal void ShowForTest(string text, int x, int y, bool bare = false)
        {
            _testLine = text; _testX = x; _testY = y; _testBare = bare;
            DrawTestLine();
        }

        /// <summary>
        /// Lane B403, for the checks and <c>--prompt-pitched</c>: the test line's window is laid out at the game's
        /// line pitch (<see cref="GameLinePitch"/>) while this is set, as a blitzball list's window is.
        /// </summary>
        internal bool TestPitched { get; set; }
        private string _testLine;
        private int _testX, _testY;
        private bool _testBare;

        // (each render, so the line stays up and takes a change of device or bindings as the game's lines do)
        // lane B250 review: a bare test line goes through the speaker split as the game's subtitles do; "{party0}" in
        // it is the first saved member's name, so a named line can be pictured in every --subtitle-name-style
        private void DrawTestLine(Snapshot? snap = null, UiText? text = null)
        {
            if (_testLine == null && !_windows.ContainsKey(15)) return;
            if (!_windows.TryGetValue(15, out var w))
                _windows[15] = w = new Window(_root, _ui, 15, _partyRect, _skipFmvRect);
            if (_testLine == null) { w.HideNow(); w.Seen = false; return; }
            // the live window's pen scale and width rule, so a test line's columns are drawn as a game window's are
            var view = _root.layout.size;
            bool viewKnown = view.x > 0 && view.y > 0 && float.IsFinite(view.x + view.y);
            string line = _testLine;
            if (snap != null && text != null && line.Contains("{party0}")
                && snap.Save.Valid && snap.Save.Members.Count > 0)
                line = line.Replace("{party0}", text.Raw(snap.Save.Members[0].Name));
            var layout = Layout(line, 0, -1, viewKnown ? PenScale(view) : ReferencePenScale);
            w.PenReach = PenReach(line);
            w.LaidBody = layout.Body;
            w.ShownLines = null;
            w.Options = Array.Empty<string>();
            int nameStyle = SubtitleNameStyleArg >= 0 ? SubtitleNameStyleArg
                : SubtitleNameStyle(UserSettings.Current.SubtitleNameStyle);
            var parts = snap != null && text != null
                ? w.GetSubtitleParts(layout.Body, _testBare, nameStyle, snap, text, HasSpeakerMark(line))
                : ("", layout.Body);
            w.SetSpeaker(parts.Item1, nameStyle);
            // lane B403: --prompt-pitched lays the test window out at the game's line pitch, as a blitzball list's
            // window is (its body's lines a pitch apart through the pitch tag), to picture its key badges there
            w.SetGamePitch(TestPitched && parts.Item2.Length != 0
                ? GameLinePitch(viewKnown ? view : new Vector2(1280, 720)) : float.NaN, LineCount(parts.Item2),
                Vector2.zero);
            w.SetBodyText(w.Pitched ? w.PitchTag + parts.Item2 : parts.Item2);
            bool keyHint = w.SetKeyHint(line, ButtonGlyphs.Version);
            Ui.Show(w.BodyWrap, layout.Body.Length != 0 && !keyHint);
            Ui.Show(w.Rows.Root, false);
            Ui.Show(w.Panel, true);
            w.Seen = true; w.State = 2; w.Openness = 1;
            w.SetBare(_testBare);
            w.SetSubtitle(_testBare && !keyHint);
            var (subMult, subPx) = SubtitleScaleNow();
            _lastSubMult = subMult; _lastSubPx = subPx;
            w.SyncSubtitleScale(subMult, subPx);
            w.SetMore(HasMorePages(_testLine));
            w.SyncBand();
            w.SyncKeyStyle();
            w.Fade.Update(2, 1, 1 / 30.0);
            w.Draw();
            w.ShowMore(true);
            w.X = _testX; w.Y = _testY; w.Place();
            w.SyncRuns();
        }

        /// <summary>
        /// One drawn frame: each window's opacity moves on toward the game's (lane B29). Between the game's updates
        /// (30 a second) this keeps a fade from stepping at the update rate.
        /// </summary>
        internal void Tick(float seconds)
        {
            if (_windows.Count > 0)
            {
                var (mult, px) = SubtitleScaleNow();
                if (Mathf.Abs(mult - _lastSubMult) > 1e-4f || Mathf.Abs(px - _lastSubPx) > 1e-4f)
                    SyncSubtitleScale();
                bool skipVis = SkipFmvButton.Instance is { IsVisible: true }
                    || SkipCutsceneButton.Instance is { IsVisible: true };
                if (skipVis != _lastSkipFmvVisible) { _lastSkipFmvVisible = skipVis; PlaceShown(); }
            }
            foreach (var w in _windows.Values)
            {
                if (!w.Shown) continue;
                w.Fade.Advance(seconds);
                w.Draw();
                if (w.KeyShown)
                {
                    w.RefreshKeyLabels(ButtonGlyphs.Version);
                    w.SyncKeyStyle();
                }
                // Lane B461: the mark stays up while a page follows; it eases in and out instead of blinking.
                // Lane B492: its fade runs on its own count from when it showed (ShowMore), never on the frame's
                // clock, so a mark that appears mid-cycle never starts half faded
                if (w.MoreWanted)
                {
                    w.ShowMore(true);
                    w.SyncMore();
                    w.FadeMore(seconds);
                }
                if (!w.Seen && !w.Fade.Visible) w.HideNow();
            }
        }

        private sealed class Window
        {
            /// <summary>Lane B461 review: the opacity the mark was last given, for tests.</summary>
            internal float MoreOpacity => More.style.opacity.value;

            internal readonly VisualElement Panel, Root, BodyWrap;
            internal readonly Label Body;
            /// <summary>Lane B403: the badges behind the body's key runs (<see cref="SyncRuns"/>).</summary>
            internal readonly VisualElement RunBoxes;
            internal readonly MenuList Rows;
            internal readonly WindowFade Fade = new();
            internal readonly int Id;
            private readonly Func<Rect> _partyRect;
            private readonly Func<Rect> _skipFmvRect;
            internal string[] Options = Array.Empty<string>();
            /// <summary>Lane B376 (checks): the body and the shown-only lines of the window's last layout.</summary>
            internal string LaidBody = "";
            internal RowLines ShownLines;
            internal int X, Y;
            internal bool UseFrameRect, Borderless;
            internal float FrameX0, FrameY0, FrameX1, FrameY1;
            internal ushort FrameAnchor;
            /// <summary>
            /// The script's anchor for a field window (<see cref="AnchorCorner"/>), -1 unknown or battle.
            /// </summary>
            internal int PointAnchor = -1;
            internal bool Seen, Shown;
            /// <summary>
            /// Lane B463b: true while an owner holds this window hidden (<see cref="HideMessageWindow"/>).
            /// </summary>
            internal bool HiddenByOwner { get; private set; }
            /// <summary>Lane B463b: drawn now: the game shows it and no owner holds it hidden.</summary>
            internal bool Draws => ShouldDrawMessageWindow(Shown, HiddenByOwner);
            /// <summary>
            /// Lane B463b: takes the owners' hold as it stands (<see cref="HideMessageWindow"/>); nothing while the
            /// hold did not change. Run when a hold moves and as the window is made, so a hold placed before its
            /// window exists holds then.
            /// </summary>
            internal void SyncOwnerHide()
            {
                bool hidden = WindowHiddenByOwner(Id);
                if (hidden == HiddenByOwner) return;
                HiddenByOwner = hidden;
                ApplyOwnerHide(Panel, hidden);
            }
            internal OnePick Pick;
            internal int Scope => (Id << 20) ^ (Pick.Opening & 0xFFFFF);
            internal void TrackOpening(int state, string text, uint update) =>
                Pick.Track(state, text, update, Rows.Confirms);
            internal void ResetOpening() => Pick.Reset(Rows.Confirms);
            /// <summary>The game's openness at the last update (0..1); -1 unknown; -2 gone from the game.</summary>
            internal float Openness = -1;
            internal int State;
            private float _drawn = -1;
            private float _maxWidth = -1;
            private float _defaultShare = DefaultMaxShare;
            private bool _tight;
            /// <summary>
            /// Review of lane B167: the farthest pen column of the text (<see cref="PenReach"/>), -1 none.
            /// </summary>
            internal int PenReach = -1;
            /// <summary>Lane B154: drawn as bare outlined text, no plate (<see cref="IsBare"/>).</summary>
            internal bool Bare { get; private set; }
            /// <summary>Lane B282: scaled by "Subtitle size" (<see cref="IsSubtitleWindow"/>).</summary>
            internal bool Subtitle { get; private set; }
            private float _appliedScale = 1f, _appliedPx = -1f;
            private int _appliedSpeakerStyle = -1;
            private float _bandOutsetX = BandOutsetX, _bandOutsetY = BandOutsetY;
            internal float SpeakerFontSizeForTest =>
                _speaker.style.fontSize.keyword != StyleKeyword.Null ? _speaker.style.fontSize.value.value
                : _speakerStyle == 2 ? SubtitleScale.BaseGoldSpeakerFontSize : SubtitleScale.BaseSpeakerFontSize;
            internal Vector2 BandOutsetForTest => new Vector2(_bandOutsetX, _bandOutsetY);
            /// <summary>Where <see cref="Place"/> put the panel before <see cref="SetTop"/> moved it.</summary>
            internal Rect PlacedBox;
            /// <summary>
            /// Lane B154: how far <see cref="SeparateBare"/> moved the panel from its anchored top (NaN none). A shift,
            /// not a top: a resize while the game is held (no window update) re-anchors the line and keeps the shift,
            /// where a kept top left a name tag at the old size's height, off its stat row.
            /// </summary>
            private float _shift = float.NaN;
            // Lane B403: the top a subtitle last took and the rounded height it was placed from; whether it moved on
            // the last place (the next layout shows how its height rounds there), and whether it keeps that top
            // against the rounding of its own height (Place)
            private float _placedTop = float.NaN, _placedHeight;
            private bool _fresh, _keeps;

            private readonly Label _speaker;
            private int _speakerStyle = -1;
            private string _subtitleInput;
            private bool _subtitleMarked;
            private int _subtitleTextVersion = -1;
            private (string Speaker, string Body) _subtitleParts;

            internal (string Speaker, string Body) GetSubtitleParts(string body, bool eligible, int style,
                Snapshot snap, UiText text, bool marked = false)
            {
                if (!eligible || style == 3 || !marked && !snap.Save.Valid)
                {
                    _subtitleInput = null;
                    return ("", body);
                }
                if (_subtitleInput == body && _subtitleMarked == marked && _subtitleTextVersion == text.CacheVersion)
                    return _subtitleParts;
                _subtitleInput = body;
                _subtitleMarked = marked;
                _subtitleTextVersion = text.CacheVersion;
                return _subtitleParts = SubtitleParts(body, true, style, snap, text, marked);
            }

            internal void SetSpeaker(string name, int style)
            {
                Ui.Show(_speaker, name.Length != 0);
                if (name.Length == 0) return;
                Ui.Text(_speaker, name);
                if (style == _speakerStyle) return;
                _speakerStyle = style;
                _speaker.EnableInClassList("subtitle-speaker-badge", style == 1);
                _speaker.EnableInClassList("subtitle-speaker-gold", style == 2);
                if (Mathf.Abs(_appliedScale - 1f) > 1e-4f) SyncSubtitleScale(_appliedScale, _appliedPx);
            }

            internal void SetSubtitle(bool subtitle) => Subtitle = subtitle;

            /// <summary>
            /// Lane B282: applies or clears inline subtitle sizing. At 100% (or on non-subtitle windows) every inline
            /// override is cleared back to <see cref="StyleKeyword.Null"/> so USS defaults apply unchanged.
            /// </summary>
            internal bool SyncSubtitleScale(float mult, float pxPerPt)
            {
                float want = Subtitle ? mult : 1f;
                bool isDefault = Mathf.Abs(want - 1f) < 1e-4f;
                int style = _speakerStyle;
                if (isDefault && Mathf.Abs(_appliedScale - 1f) < 1e-4f) return false;
                if (!isDefault && Mathf.Abs(want - _appliedScale) < 1e-4f
                    && Mathf.Abs(pxPerPt - _appliedPx) < 1e-4f && style == _appliedSpeakerStyle)
                    return false;
                _appliedScale = want;
                _appliedPx = pxPerPt;
                _appliedSpeakerStyle = style;
                if (isDefault)
                {
                    Body.style.fontSize = StyleKeyword.Null;
                    Fill.style.fontSize = StyleKeyword.Null;
                    Body.style.unityTextOutlineWidth = StyleKeyword.Null;
                    _speaker.style.fontSize = StyleKeyword.Null;
                    _speaker.style.unityTextOutlineWidth = StyleKeyword.Null;
                    _speaker.style.marginBottom = StyleKeyword.Null;
                    _speaker.style.paddingLeft = StyleKeyword.Null;
                    _speaker.style.paddingRight = StyleKeyword.Null;
                    _speaker.style.paddingTop = StyleKeyword.Null;
                    _speaker.style.paddingBottom = StyleKeyword.Null;
                    _speaker.style.borderBottomWidth = StyleKeyword.Null;
                    _bandOutsetX = BandOutsetX; _bandOutsetY = BandOutsetY;
                    Band.style.left = -BandOutsetX; Band.style.right = -BandOutsetX;
                    Band.style.top = -BandOutsetY; Band.style.bottom = -BandOutsetY;
                    _moreKeySet = false; // lane B461: the mark takes its size from the body again (SyncMore)
                    return true;
                }
                float bodyFont = SubtitleScale.CrispFontSize(SubtitleScale.BaseBodyFontSize, want, pxPerPt);
                Body.style.fontSize = bodyFont;
                Fill.style.fontSize = bodyFont;
                Body.style.unityTextOutlineWidth = SubtitleScale.BaseBodyOutlineWidth * want;
                float baseSpk = style == 2 ? SubtitleScale.BaseGoldSpeakerFontSize : SubtitleScale.BaseSpeakerFontSize;
                _speaker.style.fontSize = SubtitleScale.CrispFontSize(baseSpk, want, pxPerPt);
                _speaker.style.unityTextOutlineWidth = SubtitleScale.BaseSpeakerOutlineWidth * want;
                _speaker.style.marginBottom = Mathf.Round(2f * want);
                bool badge = style == 1;
                _speaker.style.paddingLeft = Mathf.Round((badge ? 8f : 4f) * want);
                _speaker.style.paddingRight = Mathf.Round((badge ? 8f : 4f) * want);
                _speaker.style.paddingTop = badge ? Mathf.Max(1f, Mathf.Round(want)) : 0f;
                _speaker.style.paddingBottom = badge ? Mathf.Max(1f, Mathf.Round(want)) : 0f;
                _speaker.style.borderBottomWidth = style == 2 ? Mathf.Max(1f, Mathf.Round(want)) : StyleKeyword.Null;
                _bandOutsetX = Mathf.Max(BandFeather, Mathf.Round(BandOutsetX * want));
                _bandOutsetY = Mathf.Max(BandFeather, Mathf.Round(BandOutsetY * want));
                Band.style.left = -_bandOutsetX; Band.style.right = -_bandOutsetX;
                Band.style.top = -_bandOutsetY; Band.style.bottom = -_bandOutsetY;
                _moreKeySet = false;
                return true;
            }

            internal void SetBare(bool bare)
            {
                if (bare == Bare) return;
                Bare = bare;
                Panel.EnableInClassList("message-bare", bare);
                PlaceMore();
                if (!bare) _shift = float.NaN;
                SyncBand();
            }

            /// <summary>
            /// Lane B200: the white glyphs of a bare line, a copy of <see cref="Body"/> laid over it. UI Toolkit
            /// centres
            /// <c>-unity-text-outline</c> on the glyph's edge, so B184's outline ate half its width out of every stem
            /// (the owner, genk13 at 3440×1440, UI scale 0.8: "Subtitles aren't clear enough ... stroke is okay but
            /// should only be outside. no shadow"). In the heavy style the body draws the stroke alone (a dark face
            /// with
            /// a dark outline: the glyph grown by half the outline) and this label draws the full glyph on top, so the
            /// stroke shows only outside it. Lane B216: in both looks.
            /// </summary>
            internal readonly Label Fill;
            /// <summary>
            /// Lane B248: the game's mark that another page of the message follows (a small triangle).
            /// </summary>
            internal readonly VisualElement More;
            /// <summary>Lane B248: this page ends in a break: the message goes on.</summary>
            internal bool MoreWanted => _more;
            /// <summary>Lane B248: the mark is drawn now (it blinks while wanted).</summary>
            internal bool MoreDrawn => _moreShown;
            private bool _more, _moreShown;

            /// <summary>Lane B248: whether another page of the message follows this one.</summary>
            internal void SetMore(bool more)
            {
                _more = more;
                if (!more) ShowMore(false);
            }

            /// <summary>
            /// Lane B248: the mark is shown while a page follows and <paramref name="blinkOn"/>; where, depends on
            /// the window: inside a plate's corner, or beside a bare line, which has no plate. Lane B492: from the
            /// frame it shows, its fade counts its own seconds (<see cref="FadeMore"/>): it comes in from its faintest.
            /// </summary>
            internal void ShowMore(bool on)
            {
                bool show = _more && on;
                if (show == _moreShown) return;
                _moreShown = show;
                if (show)
                {
                    SyncMore();
                    _moreAge = 0;
                    _moreStep = -1;
                    FadeMore(0);
                }
                Ui.Show(More, show);
            }

            /// <summary>
            /// Lane B461 review / B492: the mark's fade for one frame: its age since it showed (<see cref="ShowMore"/>
            /// starts it at 0, and a page's turn under a standing mark does not start it again) grows by
            /// <paramref name="seconds"/>, whatever the clock says.
            /// </summary>
            internal void FadeMore(float seconds) => FadeMoreAt(_moreAge + seconds);

            /// <summary>
            /// Lane B492: the mark as it stands <paramref name="age"/> seconds after it showed (its cycle repeats).
            /// Its opacity is written only when it moved.
            /// </summary>
            internal void FadeMoreAt(double age)
            {
                if (!_moreShown) return;
                _moreAge = age;
                int step = Mathf.Clamp(Mathf.RoundToInt((float)MoreOpacity(age) * 64f), 0, 64);
                if (step == _moreStep) return;
                _moreStep = step;
                More.style.opacity = step / 64f;
            }

            private MoreLook _moreLook;
            private bool _moreKeySet;
            private Texture2D _moreTex;
            private int _moreStep = -1;
            /// <summary>Lane B492: seconds since the mark showed, the phase of its fade.</summary>
            private double _moreAge;
            /// <summary>Lane B492, for tests: the texture the mark was baked into (null: none).</summary>
            internal Texture2D MoreTexture => _moreTex;
            /// <summary>Lane B461: whether the mark was baked for this window, and as what.</summary>
            internal bool MoreKeySet => _moreKeySet;
            internal MoreLook Look => _moreLook;

            /// <summary>
            /// Lane B461: the mark at the body's real pixel size and style: a triangle the size the body's font gives
            /// it (10 x 6 points beside a 22 pt body), its face the body's colour (the fill's, in the heavy style),
            /// under the text's stroke and shadow, baked into a texture with as many pixels as it has on the screen.
            /// Baked again only when any of that changes.
            /// </summary>
            internal void SyncMore()
            {
                float spp = PointsPerPixel > 0f ? 1f / PointsPerPixel : 1f;
                var inline = Body.style.fontSize;
                float font = inline.keyword == StyleKeyword.Undefined ? inline.value.value : 0f;
                if (!(font > 1f)) font = Body.panel != null ? Body.resolvedStyle.fontSize : 0f;
                if (!(font > 1f)) font = SubtitleScale.BaseBodyFontSize * (Subtitle ? _appliedScale : 1f);
                var body = Body.resolvedStyle;
                bool styled = Body.panel != null;
                float ow = styled ? body.unityTextOutlineWidth : 0f;
                if (!styled && Heavy) ow = SubtitleScale.BaseBodyOutlineWidth * _appliedScale;
                var oc = body.unityTextOutlineColor;
                if (!(oc.a > 0f)) oc = new Color(4f / 255f, 8f / 255f, 12f / 255f, 0.94f);
                var face = Heavy ? (styled ? Fill.resolvedStyle.color : Color.clear)
                    : styled ? body.color : Color.clear;
                if (!(face.a > 0f))
                    face = Heavy ? new Color(251f / 255f, 251f / 255f, 246f / 255f)
                        : new Color(244f / 255f, 245f / 255f, 236f / 255f);
                // The text's shadow: Unity's resolved style carries a text's outline but not its shadow, and no sheet
                // gives the message text one (ffxu.uss clears it on the heavy line), so the mark takes the body's
                // inline shadow where code sets one and otherwise none, like the text (lane B461)
                TextShadow ts = Body.style.textShadow.value;
                float scale = font / SubtitleScale.BaseBodyFontSize;
                var look = new MoreLook
                {
                    Width = Mathf.Max(4, Mathf.RoundToInt(MoreW * scale * spp)),
                    Height = Mathf.Max(3, Mathf.RoundToInt(MoreH * scale * spp)),
                    Outline = ow * 0.5f * spp,
                    // a text shadow's offset grows downwards; the mark's room grows up from its base
                    ShadowX = ts.offset.x * spp, ShadowY = -ts.offset.y * spp, Blur = ts.blurRadius * spp,
                    Face = face, OutlineColor = oc, Shadow = ts.color,
                };
                look.Pad = Mathf.CeilToInt(look.Outline + look.Blur
                    + Mathf.Max(Mathf.Abs(look.ShadowX), Mathf.Abs(look.ShadowY)));
                look.Width += 2 * look.Pad;
                look.Height += 2 * look.Pad;
                if (_moreKeySet && SameLook(in _moreLook, in look)) return;
                _moreLook = look;
                _moreKeySet = true;
                ReleaseMore();
                var t = new Texture2D(look.Width, look.Height, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    name = "ffxu-message-more",
                };
                t.SetPixels32(MorePixels(in look));
                t.Apply(false, true);
                _moreTex = t;
                More.style.backgroundImage = new StyleBackground(t);
                More.style.width = look.Width / spp;
                More.style.height = look.Height / spp;
                PlaceMore();
            }

            /// <summary>
            /// Lane B461: the triangle where it was (a plate's corner, or beside a bare line); the baked stroke and
            /// shadow room around it hangs outside that.
            /// </summary>
            private void PlaceMore()
            {
                if (!_moreKeySet) return;
                float spp = PointsPerPixel > 0f ? 1f / PointsPerPixel : 1f;
                float pad = _moreLook.Pad / spp;
                float triW = (_moreLook.Width - 2 * _moreLook.Pad) / spp;
                More.style.right = (Bare ? -(_bandOutsetX + triW + MoreOutset) : MoreInset) - pad;
                More.style.bottom = (Bare ? 0f : 2f) - pad;
            }

            private static bool SameLook(in MoreLook a, in MoreLook b) =>
                a.Width == b.Width && a.Height == b.Height && a.Pad == b.Pad && a.Outline == b.Outline
                && a.ShadowX == b.ShadowX && a.ShadowY == b.ShadowY && a.Blur == b.Blur
                && a.Face == b.Face && a.OutlineColor == b.OutlineColor && a.Shadow.Equals(b.Shadow);

            private void ReleaseMore()
            {
                if (_moreTex == null) return;
                if (Application.isPlaying) UnityEngine.Object.Destroy(_moreTex);
                else UnityEngine.Object.DestroyImmediate(_moreTex);
                _moreTex = null;
            }

            /// <summary>
            /// Lane B492: the view's teardown (<see cref="MessageView.Dispose"/>): the baked mark is released and the
            /// window forgets it, so one shown again bakes anew (<see cref="SyncMore"/>) rather than drawing a texture
            /// that is gone. Harmless twice.
            /// </summary>
            internal void RetireMore()
            {
                ReleaseMore();
                if (!_moreKeySet) return;
                _moreKeySet = false;
                More.style.backgroundImage = StyleKeyword.Null;
            }
            /// <summary>
            /// Lane B200: drawn in the heavy style (<see cref="HeavyStyle"/>): bold, stroke outside, no shadow.
            /// </summary>
            internal bool Heavy { get; private set; }

            /// <summary>
            /// Lane B200: the body's text, and the fill's copy of it (no per-frame allocation; review of B200:
            /// <c>&lt;mark&gt;</c> tags are stripped on the heavy stroke layer and cached until the text changes). Lane
            /// B403: a text that names buttons has its lines broken around its key runs (<see cref="SyncRuns"/>).
            /// </summary>
            internal void SetBodyText(string text)
            {
                text ??= "";
                if (!string.Equals(text, _rawBody, StringComparison.Ordinal))
                {
                    _rawBody = text;
                    _hasRuns = KeyRunText.Has(text);
                    _laid = "";
                    _laidRuns = false;
                    LaidLines = 0;
                    // a text without runs takes its badges with it
                    if (!_hasRuns) HideRuns();
                }
                ApplyBodyText();
            }
            private string _rawBody = "", _shownBody = "", _shownStroke = "";
            private string _laid = "";
            private bool _hasRuns, _laidRuns, _shownNoWrap, _runsHeavy;
            private float _runsWidth = float.NaN, _runsSize = float.NaN, _runsHeight = float.NaN,
                _runsIndent = float.NaN, _runsNatural = float.NaN, _runsPitch = float.NaN;
            private readonly List<KeyRunText.GlyphRun> _runs = new();
            private readonly List<VisualElement> _runBoxes = new();
            private KeyRunText.RunBox[] _runAt = Array.Empty<KeyRunText.RunBox>();
            private bool[] _runShown = Array.Empty<bool>();
            private Func<string, float> _advance;
            // Lane B403: each run's ink, its top and its bottom in em (the font's figures); NaN when the font tells not
            private float[] _runInk = Array.Empty<float>();
            /// <summary>Lane B403: the lines of the body as its runs laid them out (0 when they did not).</summary>
            internal int LaidLines { get; private set; }
            internal bool RunsLaid => _laidRuns;
            internal float RunSize => _runsSize;
            /// <summary>Lane B403: the badges' height as last placed (points); 0 when there are none.</summary>
            internal float RunBoxHeight => _runsBox;
            private float _runsBox;
            /// <summary>
            /// Lane B403: the natural line of the body's font, as its label lays its lines (<see cref="Pitch"/> where
            /// that could not be measured): the first line's baseline is its share of it
            /// (<see cref="KeyRunText.AscentRatio"/>) below the text's top, whoever sets the lines' pitch after it.
            /// </summary>
            internal float RunNatural => float.IsNaN(_runsNatural) ? Pitch : _runsNatural;
            /// <summary>
            /// Lane B403: how far the body's lines lie apart as the text engine lays them (<see cref="RunNatural"/>,
            /// or what a pitched body's tag makes it; <see cref="Pitch"/> where it could not be measured): the
            /// badges take it, never the window's pitch.
            /// </summary>
            internal float RunPitch => float.IsNaN(_runsPitch) ? Pitch : _runsPitch;
            internal float BodyIndent => _bodyIndent;

            /// <summary>
            /// The body's text on its labels: its runs' layout when it has one (<c>_laid</c>, its lines broken around
            /// the runs, the label set never to break them itself), else the text as given, with
            /// <see cref="StripMarks"/> on the heavy stroke layer. Sets nothing that is already set.
            /// </summary>
            private void ApplyBodyText()
            {
                string shown = _laidRuns ? _laid : _rawBody;
                if (!string.Equals(shown, _shownBody, StringComparison.Ordinal))
                {
                    _shownBody = shown;
                    _shownStroke = StripMarks(shown);
                }
                if (_laidRuns != _shownNoWrap)
                {
                    _shownNoWrap = _laidRuns;
                    Body.style.whiteSpace = _laidRuns ? WhiteSpace.NoWrap : (StyleEnum<WhiteSpace>)StyleKeyword.Null;
                    Fill.style.whiteSpace = _laidRuns ? WhiteSpace.NoWrap : (StyleEnum<WhiteSpace>)StyleKeyword.Null;
                }
                Ui.Text(Body, Heavy ? _shownStroke : shown);
                Ui.Text(Fill, shown);
            }

            /// <summary>
            /// Lane B403: the body's key runs (<see cref="KeyRunText"/>) laid out: its lines broken at the width the
            /// window gives its text by <see cref="KeyRunText.Wrap"/> (a line ends before a key or after it, never
            /// inside one) and a badge (<c>.message-key-run</c>) put behind each run, on its line, around its glyph.
            /// Run when the text is set and after each layout pass (<see cref="PlaceAndSync"/>): the lines are broken
            /// again when the width, the font size, the line height, the indent or the weight changed. A text without
            /// runs costs one check.
            /// </summary>
            internal void SyncRuns()
            {
                if (!_hasRuns) return;
                if (Body.panel == null || BodyWrap.style.display.value == DisplayStyle.None)
                {
                    Ui.Show(RunBoxes, false);
                    return;
                }
                RunBoxes.EnableInClassList("message-key-runs-classic", FFXU.Runtime.Looks.LiveLook.Classic);
                float width = RunWidth(), size = Body.resolvedStyle.fontSize, height = FontLineHeight();
                bool known = Same(width, width) && Same(size, size) && size > 0f && height > 0f;
                float room = known ? width - _bodyIndent - 0.5f : 0f;
                if (known && room > 1f)
                {
                    if (!_laidRuns || !Same(width, _runsWidth) || !Same(size, _runsSize) || !Same(height, _runsHeight)
                        || !Same(_bodyIndent, _runsIndent) || Heavy != _runsHeavy)
                    {
                        _runsWidth = width; _runsSize = size; _runsHeight = height; _runsIndent = _bodyIndent;
                        _runsHeavy = Heavy;
                        _runsNatural = AdvanceOf("");
                        _runsPitch = PitchTag.Length > 0 ? AdvanceOf(PitchTag) : _runsNatural;
                        if (!(_runsNatural > 1f) || !float.IsFinite(_runsNatural))
                            _runsNatural = Pitched ? Pitch : height;
                        if (!(_runsPitch > 1f) || !float.IsFinite(_runsPitch))
                            _runsPitch = Pitched ? Pitch : _runsNatural;
                        _probe = Measure("0");
                        _laid = KeyRunText.Wrap(_rawBody, room, Measure);
                        _laidRuns = true;
                        LaidLines = LineCount(_laid);
                        if (Pitched) Body.style.height = LaidLines * Pitch;
                    }
                }
                else if (_laidRuns)
                {
                    _laidRuns = false;
                    LaidLines = 0;
                    if (Pitched) Body.style.height = _pitchLines * Pitch;
                }
                ApplyBodyText();
                if (_laidRuns) PlaceRuns(Body.contentRect.width > 1f ? Body.contentRect.width : width);
                else Ui.Show(RunBoxes, false);
            }

            /// <summary>
            /// Lane B403: how wide the body's text may be (points): the window's width limit (the share of the view it
            /// may take, less any limit <see cref="Place"/> gave it) without the panel's and the body wrapper's own
            /// paddings, borders and margins. NaN when the view is not laid out.
            /// </summary>
            private float RunWidth()
            {
                var view = Root.contentRect.size;
                if (!(view.x > 1f) || !float.IsFinite(view.x)) view = Root.layout.size;
                if (!(view.x > 1f) || !float.IsFinite(view.x)) return float.NaN;
                float limit = view.x * _defaultShare;
                if (_maxWidth > 0f && _maxWidth < limit) limit = _maxWidth;
                var panel = Panel.resolvedStyle;
                var wrap = BodyWrap.resolvedStyle;
                return limit - panel.paddingLeft - panel.paddingRight - panel.borderLeftWidth - panel.borderRightWidth
                    - wrap.marginLeft - wrap.marginRight - wrap.paddingLeft - wrap.paddingRight;
            }

            private float Measure(string text) =>
                Body.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f,
                    VisualElement.MeasureMode.Undefined).x;

            /// <summary>
            /// Lane B403: how far <paramref name="text"/> moves the pen (points), with a digit after it: the label's
            /// measure of a text that ends in a space leaves the space out, and half of one is a visible step sideways.
            /// <c>_probe</c> is the digit's own width.
            /// </summary>
            private float Advance(string text) => Measure(text + "0") - _probe;
            private float _probe;

            private static bool Same(float a, float b) => !float.IsNaN(a) && Mathf.Abs(a - b) < 0.01f;

            /// <summary>
            /// Lane B403: a badge behind each run of <c>_laid</c>, from the label's own measures of its line: where the
            /// run's padding begins and ends (a pen move or pen spaces before it are honoured, their px the screen's
            /// pixels as the text engine takes them, <see cref="PointsPerPixel"/>; a right-aligned line is taken from
            /// its right edge, <paramref name="content"/> the text's width), and on its line around its
            /// glyph: the text's badges one height (over the tallest of their inks, the font's figures,
            /// <see cref="KeyRunText.Ink"/>, and no taller than the lines leave,
            /// <see cref="KeyRunText.BoxHeightEm(float, float, float, float)"/>), each with the ink of its glyph in
            /// its middle (<see cref="KeyRunText.BoxTopEm"/>; where the font tells not, <see cref="KeyRunText.TopEm"/>
            /// em above the line's baseline, the line's ascent below its top, <see cref="KeyRunText.HeightEm"/> em
            /// high), on the lines as the text engine lays them (<see cref="AdvanceOf"/>), never narrower than high.
            /// Sets a style only when the badge moved.
            /// </summary>
            private void PlaceRuns(float content)
            {
                string text = _laid;
                KeyRunText.Find(text, _runs);
                int n = _runs.Count;
                while (_runBoxes.Count < n)
                {
                    var made = new VisualElement { name = "message-key-run", pickingMode = PickingMode.Ignore };
                    made.AddToClassList("message-key-run");
                    RunBoxes.Add(made);
                    _runBoxes.Add(made);
                }
                if (_runShown.Length < n) Array.Resize(ref _runShown, Math.Max(n, _runShown.Length * 2));
                // the lines as the text engine lays them, the first line's baseline its share of the font's natural
                // line below the text's top: the badges go under the glyphs as drawn
                float size = _runsSize, pitch = RunPitch, natural = RunNatural;
                var body = Body.resolvedStyle;
                var wrap = BodyWrap.resolvedStyle;
                var font = body.unityFontDefinition.fontAsset;
                float stroke = Heavy ? body.unityTextOutlineWidth * 0.5f / size : 0f;
                // the badges are absolute (in the wrapper's padding box); the body's indent is its own padding
                float left = wrap.paddingLeft + body.marginLeft + body.paddingLeft, perPoint = PointsPerPixel;
                float up = wrap.paddingTop + body.marginTop + body.paddingTop + PitchedLineShift;
                // Lead review: Render calls this at every game update while a text with keys is shown; its measures
                // cut substrings, so it runs only when what places the badges changed (else 0 B a frame)
                if (ReferenceEquals(text, _placedText) && Same(content, _placedContent) && Same(left, _placedLeft)
                    && Same(up, _placedUp) && Same(perPoint, _placedPerPoint) && Same(pitch, _placedPitch)
                    && Same(natural, _placedAscent) && Same(stroke, _placedStroke) && Same(size, _placedSize)
                    && ReferenceEquals(font, _placedFont))
                {
                    PlacePitchedPad(n);
                    return;
                }
                _placedText = text; _placedContent = content; _placedLeft = left; _placedUp = up;
                _placedPerPoint = perPoint; _placedPitch = pitch; _placedAscent = natural; _placedStroke = stroke;
                _placedSize = size; _placedFont = font;
                // lane B465: one placement for a window and a plain label (KeyRunText.Place)
                float height = KeyRunText.Place(text, _runs, font, size, stroke, natural, pitch, content, perPoint, 0f,
                    16f, _advance ??= Advance, ref _runAt, ref _runInk);
                _runsBox = height;
                for (int i = 0; i < n; i++)
                {
                    ref KeyRunText.RunBox at = ref _runAt[i];
                    var box = _runBoxes[i];
                    if (!_runShown[i]) { _runShown[i] = true; Ui.Show(box, true); }
                    if (!Near(box.style.left, left + at.X)) box.style.left = left + at.X;
                    if (!Near(box.style.top, up + at.Y)) box.style.top = up + at.Y;
                    if (!Near(box.style.width, at.W)) box.style.width = at.W;
                    if (!Near(box.style.height, height)) box.style.height = height;
                }
                PlacePitchedPad(n);
            }

            // last placement's inputs (lead review of B403): PlaceRuns skips its measures while they hold
            private string _placedText;
            private float _placedContent = float.NaN, _placedLeft = float.NaN, _placedUp = float.NaN,
                _placedPerPoint = float.NaN, _placedPitch = float.NaN, _placedAscent = float.NaN,
                _placedStroke = float.NaN, _placedSize = float.NaN;
            private UnityEngine.TextCore.Text.FontAsset _placedFont;

            /// <summary>
            /// Lane B403: a pitched body is its lines' pitches high with its own padding inside that (lane B167),
            /// and its lines are the tag's measure from below that padding: the badges of its last line can stand
            /// past the body's end. A window with no rows under its body has the plate keep room for them below
            /// the text, the game's own room there when that is wider. Run after every placement (it reads the
            /// layout pass's results), and it hides badges past <paramref name="n"/>.
            /// </summary>
            private void PlacePitchedPad(int n)
            {
                if (Pitched && Rows.Root.style.display.value == DisplayStyle.None
                    && Body.layout.height > 0f)
                {
                    // the badges and the body lie in one frame, the wrapper's (the layout pass keeps both current)
                    float under = _pitchPad.y;
                    for (int i = 0; i < n; i++)
                        under = Mathf.Max(under, _runBoxes[i].layout.yMax - Body.layout.yMax
                            - Body.resolvedStyle.marginBottom - BodyWrap.resolvedStyle.paddingBottom
                            + BodyWrap.resolvedStyle.marginBottom);
                    if (!Near(Panel.style.paddingBottom, under)) Panel.style.paddingBottom = under;
                }
                for (int i = n; i < _runBoxes.Count && i < _runShown.Length; i++)
                    if (_runShown[i]) { _runShown[i] = false; Ui.Show(_runBoxes[i], false); }
                Ui.Show(RunBoxes, n != 0);
            }

            /// <summary>
            /// Lane B403: points per pixel of the body's panel (the inverse of its scaled pixels per point). The text
            /// engine takes a rich-text tag's <c>px</c> as pixels on the screen: <c>&lt;pos=Npx&gt;</c> puts the pen N
            /// pixels from the line's start at every panel scale (the stills at 85, 100 and 125% show it), and so the
            /// badge goes under the glyph as drawn. 1 where the body is in no panel.
            /// </summary>
            private float PointsPerPixel
            {
                get
                {
                    float px = Body.panel != null ? Body.scaledPixelsPerPoint : 1f;
                    return px > 0f && float.IsFinite(px) ? 1f / px : 1f;
                }
            }

            private static bool Near(StyleLength style, float value) =>
                style.keyword == StyleKeyword.Undefined && Mathf.Abs(style.value.value - value) < 0.05f;

            /// <summary>
            /// Lane B403: the badges stand behind the body's text, and in the heavy style between its stroke layer and
            /// its fill (the fill's glyph covers the stroke's, so the key has none of its own over its badge).
            /// </summary>
            private void OrderRuns()
            {
                int at = BodyWrap.IndexOf(RunBoxes);
                if (Heavy)
                {
                    if (at != 0) RunBoxes.SendToBack(); // order: lane B403, the badges stand behind the body's stroke
                    FFXU.Runtime.UI.UiOrder.PlaceAfter(RunBoxes, Body);
                }
                else if (at != 0) RunBoxes.SendToBack(); // order: lane B403, the badges stand behind the body's text
            }

            /// <summary>Lane B403: no runs shown (the window closed or its text is a key hint's block).</summary>
            private void ClearRuns()
            {
                _laid = "";
                _laidRuns = false;
                LaidLines = 0;
                HideRuns();
                ApplyBodyText();
            }

            /// <summary>Lane B403: every badge hidden (the text names no key now).</summary>
            private void HideRuns()
            {
                _placedText = null; // the next placement shows them again

                for (int i = 0; i < _runBoxes.Count && i < _runShown.Length; i++)
                    if (_runShown[i]) { _runShown[i] = false; Ui.Show(_runBoxes[i], false); }
                Ui.Show(RunBoxes, false);
            }

            /// <summary>
            /// Lane B403, for the checks: the badges as placed ("<c>line:x,y,w,h</c> each, in points from the text's
            /// top left).
            /// </summary>
            internal string RunsForTest()
            {
                if (!_laidRuns || _runs.Count == 0) return null;
                var sb = new StringBuilder();
                for (int i = 0; i < _runs.Count; i++)
                {
                    ref KeyRunText.RunBox at = ref _runAt[i];
                    sb.Append(i == 0 ? "" : ";").Append(at.Line).Append(':')
                        .Append(Round(at.X)).Append(',').Append(Round(at.Y)).Append(',')
                        .Append(Round(at.W)).Append(',').Append(Round(at.H));
                }
                return sb.ToString();
            }

            private static string Round(float value) =>
                (Mathf.RoundToInt(value * 100f) / 100f).ToString("0.##", CultureInfo.InvariantCulture);

            /// <summary>
            /// Lane B403: after a layout pass: the window is placed, then its key runs (their width may have moved).
            /// </summary>
            internal void PlaceAndSync()
            {
                Place();
                SyncRuns();
                if (_moreShown) SyncMore();
            }

            /// <summary>
            /// Lane B200: the bare line's style: the heavy style (Lato Bold, the stroke outside the glyph, no shadow),
            /// in both looks (lane B216); a window with a plate inherits the UI's Lato Regular.
            /// </summary>
            private void SyncStyle()
            {
                bool heavy = HeavyStyle(Bare);
                if (heavy == Heavy && Bare == _styledBare && _styled) return;
                _styled = true;
                _styledBare = Bare;
                Heavy = heavy;
                Panel.EnableInClassList("message-heavy", heavy);
                Ui.Show(Fill, heavy);
                Body.style.unityFontDefinition = _ui == null || !Bare ? new StyleFontDefinition(StyleKeyword.Null)
                    : _ui.SubtitleBoldFont;
                Fill.style.unityFontDefinition = Body.style.unityFontDefinition;
                ApplyBodyText();
                OrderRuns();
            }
            private bool _styled, _styledBare;

            /// <summary>
            /// Lane B154: the soft band behind a bare line (Settings › Interface › "Subtitle background"): a feathered,
            /// low-alpha dark shade under the text only (no edges, no plate), so the line reads over a bright beach or
            /// the stadium's lights (the outline alone measured 1.0:1 there against a 4.5:1 target). Lane B216: in both
            /// looks.
            /// </summary>
            internal readonly VisualElement Band;

            internal void SyncBand()
            {
                Ui.Show(Band, Bare && BandWanted());
                SyncStyle();
            }

            /// <summary>
            /// Lane B167: the game's line pitch this window is laid out at (UI points), NaN FFXU's own.
            /// </summary>
            internal float Pitch { get; private set; } = float.NaN;
            internal bool Pitched => !float.IsNaN(Pitch);
            /// <summary>The rich-text tag that sets the body's line pitch (<see cref="PitchLineTag"/>).</summary>
            internal string PitchTag { get; private set; } = "";

            /// <summary>
            /// Lane B167: lays the body's lines and the rows at <paramref name="pitch"/> (the game's 16-row line,
            /// <see cref="GameLinePitch"/>), or back at FFXU's own (NaN): the rows a fixed height, the body's lines
            /// through a line-height tag and no gap between the body and the rows, so line n of the window is
            /// n pitches below its first, as the game draws it.
            /// </summary>
            internal void SetGamePitch(float pitch, int bodyLines, Vector2 padding)
            {
                bool off = float.IsNaN(pitch);
                bool same = off ? float.IsNaN(Pitch) : Mathf.Abs(pitch - Pitch) < 0.01f && bodyLines == _pitchLines
                    && Mathf.Abs(padding.x - _pitchPad.x) < 0.01f && Mathf.Abs(padding.y - _pitchPad.y) < 0.01f;
                if (same) return;
                Pitch = pitch;
                _pitchLines = bodyLines;
                _pitchPad = padding;
                PitchTag = off ? "" : PitchLineTag(pitch);
                Rows.RowHeight = pitch;
                Panel.EnableInClassList("message-pitched", !off);
                if (off)
                {
                    BodyWrap.style.marginTop = StyleKeyword.Null; BodyWrap.style.marginBottom = StyleKeyword.Null;
                    Body.style.height = StyleKeyword.Null;
                    Panel.style.paddingTop = StyleKeyword.Null; Panel.style.paddingBottom = StyleKeyword.Null;
                    return;
                }
                // the body takes exactly its lines' pitches, so the first row is the next line down
                BodyWrap.style.marginTop = 0f; BodyWrap.style.marginBottom = 0f;
                // lane B403: with more lines once its key runs broke them (SyncRuns)
                Body.style.height = (_laidRuns ? LaidLines : bodyLines) * pitch;
                // the game's frame padding above and below the text (its style's, through the 416 rows)
                Panel.style.paddingTop = padding.x; Panel.style.paddingBottom = padding.y;
            }

            private int _pitchLines;
            private Vector2 _pitchPad;
            private bool[] _rowEnabled = Array.Empty<bool>();
            private int _extraShown;

            /// <summary>
            /// Lane B180: the game's rows, with the lines it shows among them but never stops on (<paramref
            /// name="lines"/>, drawn in place as the game draws them, their own row each); laid out in the game's
            /// columns when <paramref name="cells"/> says so (one row a tap still).
            /// </summary>
            internal void PresentRows(
                string[] options, int cursor, RowLines lines, (int Line, int PenX)[] cells, float penScale)
            {
                int n;
                if (lines == null)
                {
                    n = options.Length;
                    Rows.GameRows = null;
                    Rows.AbsoluteCursor = -1;
                    Rows.Present(options, cursor, Scope);
                }
                else
                {
                    n = lines.Text.Length;
                    if (_rowEnabled.Length != n) _rowEnabled = new bool[n];
                    for (int i = 0; i < n; i++) _rowEnabled[i] = lines.Row[i] >= 0;
                    Rows.GameRows = lines.Row;
                    // the walk counts in the game's rows, not the lines drawn
                    Rows.AbsoluteCursor = cursor;
                    Rows.Present(lines.Text, lines.LineOf(cursor), Scope, _rowEnabled, null);
                }
                for (int i = 0; i < Math.Max(n, _extraShown); i++)
                    Rows.RowElement(i)?.EnableInClassList("message-row-extra",
                        lines != null && i < n && lines.Row[i] < 0);
                _extraShown = n;
                float height = float.IsNaN(Pitch) ? GridRowHeight : Pitch;
                bool grid = cells != null && lines == null;
                Rows.RingWrap = grid;
                Rows.Total = grid ? options.Length : int.MaxValue;
                Rows.SetCells(grid ? CellRects(cells, penScale, height) : null);
                Panel.EnableInClassList("message-grid", grid);
            }

            /// <summary>Lane B180: a grid row's height when the window keeps FFXU's line box (UI points).</summary>
            internal const float GridRowHeight = 32f;

            /// <summary>
            /// Lane B154: a top set by <see cref="SeparateBare"/> (for the box <see cref="Place"/> last gave,
            /// <see cref="PlacedBox"/>), kept as a shift from the anchor; NaN gives the place back to the anchor.
            /// </summary>
            internal void SetTop(float top)
            {
                float shift = SeparationShift(PlacedBox.y, top);
                bool same = float.IsNaN(shift) ? float.IsNaN(_shift) : Mathf.Abs(shift - _shift) < 0.05f;
                if (same) return;
                _shift = shift;
                Place();
            }

            /// <summary>
            /// Lane B361: the body as a key hint. A <paramref name="raw"/> whose every line is one button icon and
            /// words (<see cref="KeyHintRows.Parse"/>) is drawn as a block: each line's key a badge, its words beside
            /// it, all from one left edge. Any other text (null too) is the rich text in <see cref="Body"/> again.
            /// <paramref name="version"/> (<see cref="ButtonGlyphs.Version"/>) re-labels the badges when the device
            /// or a binding changed. Says whether the block is shown.
            /// </summary>
            internal bool SetKeyHint(string raw, int version)
            {
                if (!string.Equals(raw, _keyRaw, StringComparison.Ordinal))
                {
                    _keyRaw = raw;
                    _keyRows = raw == null ? null : KeyHintRows.Parse(raw);
                    _keyBuilt = false;
                }
                if (_keyRows == null)
                {
                    if (KeyShown) { Ui.Show(Keys, false); KeyShown = false; }
                    return false;
                }
                if (!_keyBuilt) BuildKeys(version);
                else if (version != _keyVersion) LabelKeys(version);
                if (!KeyShown) { Ui.Show(Keys, true); KeyShown = true; }
                SyncKeyStyle();
                return true;
            }
            private string _keyRaw = "";
            private KeyHintRows _keyRows;
            private bool _keyBuilt;
            private int _keyVersion = -1;
            private int _keyClassic = -1, _keyHeavy = -1;
            internal bool KeyShown { get; private set; }
            internal readonly VisualElement Keys, KeyColumn, WordColumn;
            private readonly List<Label> _keyBadges = new(), _keyWords = new(), _keyFills = new();

            private void BuildKeys(int version)
            {
                _keyBuilt = true;
                _keyHeavy = -1;
                KeyColumn.Clear();
                WordColumn.Clear();
                _keyBadges.Clear();
                _keyWords.Clear();
                _keyFills.Clear();
                for (int i = 0; i < _keyRows.Count; i++)
                {
                    var badge = new Label { name = "message-key", pickingMode = PickingMode.Ignore };
                    badge.enableRichText = false;
                    badge.AddToClassList("message-key");
                    KeyColumn.Add(badge);
                    _keyBadges.Add(badge);
                    var wrap = new VisualElement { name = "message-key-word-wrap", pickingMode = PickingMode.Ignore };
                    wrap.AddToClassList("message-key-word-wrap");
                    WordColumn.Add(wrap);
                    Label words = Ui.Label(wrap, "ui-copy", _keyRows[i].Words);
                    words.name = "message-key-text";
                    words.AddToClassList("message-key-text");
                    words.enableRichText = false;
                    _keyWords.Add(words);
                    var fill = new Label(_keyRows[i].Words)
                    {
                        name = "message-key-fill",
                        enableRichText = false,
                        pickingMode = PickingMode.Ignore,
                    };
                    fill.AddToClassList("ui-copy");
                    fill.AddToClassList("message-fill");
                    fill.AddToClassList("message-key-fill");
                    Ui.Show(fill, Heavy);
                    wrap.Add(fill);
                    _keyFills.Add(fill);
                }
                LabelKeys(version);
            }

            private void LabelKeys(int version)
            {
                _keyVersion = version;
                for (int i = 0; i < _keyRows.Count; i++)
                    Ui.Text(_keyBadges[i], _keyRows.Label(i, UserSettings.Current, ButtonGlyphs.Current));
            }

            /// <summary>Updates badges when the device or bindings change between game updates (0 B steady).</summary>
            internal void RefreshKeyLabels(int version)
            {
                if (KeyShown && _keyRows != null && version != _keyVersion) LabelKeys(version);
            }

            /// <summary>
            /// The words take the body's face, size and heavy-fill state; the badges follow Classic look.
            /// </summary>
            internal void SyncKeyStyle()
            {
                if (!KeyShown) return;
                int classic = FFXU.Runtime.Looks.LiveLook.Classic ? 1 : 0;
                if (classic != _keyClassic)
                {
                    _keyClassic = classic;
                    Keys.EnableInClassList("message-keys-classic", classic != 0);
                }
                int heavy = Heavy ? 1 : 0;
                bool heavyChanged = heavy != _keyHeavy;
                _keyHeavy = heavy;
                for (int i = 0; i < _keyWords.Count; i++)
                {
                    Label words = _keyWords[i];
                    Label fill = _keyFills[i];
                    if (!words.style.unityFontDefinition.Equals(Body.style.unityFontDefinition))
                        words.style.unityFontDefinition = Body.style.unityFontDefinition;
                    if (!words.style.fontSize.Equals(Body.style.fontSize))
                        words.style.fontSize = Body.style.fontSize;
                    if (!fill.style.unityFontDefinition.Equals(Body.style.unityFontDefinition))
                        fill.style.unityFontDefinition = Body.style.unityFontDefinition;
                    if (!fill.style.fontSize.Equals(Body.style.fontSize))
                        fill.style.fontSize = Body.style.fontSize;
                    if (heavyChanged)
                        Ui.Show(fill, heavy != 0);
                }
            }

            /// <summary>Lane B361, for tests and the self-test: the block's badges and its word labels.</summary>
            internal bool KeyHint(out Label[] badges, out Label[] words)
            {
                badges = _keyBadges.ToArray();
                words = _keyWords.ToArray();
                return KeyShown;
            }

            internal void SyncTight()
            {
                // Lane B154: a corner-placed window (a name tag, a small menu) or a plateless one is as wide as its
                // text, as the game's is; the dialogue minimum made a four-letter name box a fifth of the screen wide.
                // Lane B184: a bare battle line (placed in the game's TO rectangle) is as wide as its text too, so the
                // rectangle's anchor (its centre, for the battle subtitles) puts the text where the game's is.
                bool tight = Bare || !UseFrameRect && IsCornerAnchor(PointAnchor);
                if (tight == _tight) return;
                _tight = tight;
                Panel.style.minWidth = tight ? 0f
                    : _maxWidth < 0 ? DefaultMinWidth : Mathf.Min(DefaultMinWidth, _maxWidth);
            }
            private readonly Ui _ui;

            internal Window(VisualElement root, Ui ui, int id, Func<Rect> partyRect, Func<Rect> skipFmvRect = null)
            {
                _ui = ui;
                Root = root;
                Id = id;
                _partyRect = partyRect;
                _skipFmvRect = skipFmvRect;
                Panel = Ui.Panel(root, "message-" + id);
                Band = new VisualElement { name = "bare-band", pickingMode = PickingMode.Ignore };
                Band.AddToClassList("message-band");
                Band.style.backgroundImage = new StyleBackground(BandTexture());
                Band.style.left = -BandOutsetX; Band.style.right = -BandOutsetX;
                Band.style.top = -BandOutsetY; Band.style.bottom = -BandOutsetY;
                Band.style.unitySliceLeft = BandFeather; Band.style.unitySliceRight = BandFeather;
                Band.style.unitySliceTop = BandFeather; Band.style.unitySliceBottom = BandFeather;
                Ui.Show(Band, false);
                Panel.Add(Band);
                Panel.style.minWidth = DefaultMinWidth;
                Panel.style.maxWidth = Length.Percent(DefaultShareNow() * 100f); // lane B280
                // lane B29: its opacity changes every frame of a fade: a colour update, not a re-tessellation
                Panel.usageHints = UsageHints.DynamicColor;
                // review of lane B200: wrap Body and Fill together so Yoga stretches Fill (position: absolute, 0/0/0/0)
                // to Body's exact box in the same layout pass (no GeometryChangedEvent lag on open, wrap or type-out)
                BodyWrap = new VisualElement { name = "message-body", pickingMode = PickingMode.Ignore };
                BodyWrap.AddToClassList("message-body");
                _speaker = Ui.Label(Panel, "subtitle-speaker");
                _speaker.enableRichText = false;
                Ui.Show(_speaker, false);
                Panel.Add(BodyWrap);
                // Lane B403: the badges behind the body's key runs (SyncRuns), under the text, and under its fill in
                // the heavy style
                RunBoxes = new VisualElement { name = "message-key-runs", pickingMode = PickingMode.Ignore };
                RunBoxes.AddToClassList("message-key-runs");
                RunBoxes.style.position = Position.Absolute;
                RunBoxes.style.left = 0; RunBoxes.style.top = 0; RunBoxes.style.right = 0; RunBoxes.style.bottom = 0;
                Ui.Show(RunBoxes, false);
                BodyWrap.Add(RunBoxes);
                // Lane B361: a key hint's rows (SetKeyHint), drawn in place of the body's text
                Keys = new VisualElement { name = "message-keys", pickingMode = PickingMode.Ignore };
                Keys.AddToClassList("message-keys");
                KeyColumn = new VisualElement { name = "message-key-column", pickingMode = PickingMode.Ignore };
                KeyColumn.AddToClassList("message-key-column");
                WordColumn = new VisualElement { name = "message-key-words", pickingMode = PickingMode.Ignore };
                WordColumn.AddToClassList("message-key-words");
                Keys.Add(KeyColumn);
                Keys.Add(WordColumn);
                Ui.Show(Keys, false);
                Panel.Add(Keys);
                Body = Ui.Label(BodyWrap);
                Body.enableRichText = true;
                // lane B200: the fill over the body's stroke (Remastered bare lines), a sibling in BodyWrap (a child of
                // Body would turn off the label's own text measure: Yoga measures only leaf nodes)
                Fill = new Label { name = "bare-fill", enableRichText = true, pickingMode = PickingMode.Ignore };
                Fill.AddToClassList("ui-copy");
                Fill.AddToClassList("message-fill");
                Ui.Show(Fill, false);
                BodyWrap.Add(Fill);
                // Lane B248: the game's mark that another page of the message follows, at the plate's bottom right
                More = new VisualElement { name = "message-more", pickingMode = PickingMode.Ignore };
                More.style.position = Position.Absolute;
                More.usageHints = UsageHints.DynamicColor; // lane B461: its opacity fades every frame
                Ui.Show(More, false);
                Panel.Add(More);
                Rows = ui.Menu(Panel, "choices");
                Rows.RichText = true;
                Rows.GameMenu = FFXU.Interop.GameMenuKind.DialogChoice;
                // lane B29: the rows drive the game only while it holds this window open on its choice
                // lane B154: and only until a click has confirmed it once (no second pick landing in the next window
                // the game opens in the same place before this one is seen to close)
                Rows.GameMenuOpen = () => Seen && State == 2 && Openness != -2 && Pick.Armed(Rows.Confirms);
                // lane B403: and its key runs are laid out again after the pass (their width may have moved)
                Panel.RegisterCallback<GeometryChangedEvent>(_ => PlaceAndSync());
                Root.RegisterCallback<GeometryChangedEvent>(_ => PlaceAndSync());
            }

            /// <summary>The opacity of the fade, set only when it changed (no style churn on a still window).</summary>
            /// <summary>
            /// Lane B180: the body's lines start where the rows' text does (<see cref="BodyAtRowText"/>), measured from
            /// the first row as laid out (the cursor cell's width at this size), or at the window's edge again.
            /// </summary>
            internal void AlignBody(bool on)
            {
                float want = 0f;
                if (on)
                {
                    var text = Rows.RowTextElement(0);
                    float measured = text != null && Body.panel != null
                        ? text.worldBound.xMin - Body.worldBound.xMin : float.NaN;
                    want = BodyIndent(measured);
                }
                if (Mathf.Abs(want - _bodyIndent) < 0.5f) return;
                _bodyIndent = want;
                Body.style.paddingLeft = want > 0f ? want : StyleKeyword.Null;
                // lane B200: Fill spans BodyWrap (0/0/0/0), so it takes the same left indent as Body
                Fill.style.paddingLeft = want > 0f ? want : StyleKeyword.Null;
            }

            private float _bodyIndent;

            /// <summary>
            /// Lane B299: a pitched body's lines centred in their pitch bands (<see cref="PitchedLineOffset"/>), from
            /// one line of the body's font measured at its size (again only when the size, weight or face changes);
            /// FFXU's own layout (not pitched) puts nothing.
            /// </summary>
            internal void CentrePitchedLines()
            {
                if (!Pitched) { ApplyPitchedLineHeight(float.NaN); return; }
                float lineHeight = FontLineHeight();
                if (lineHeight > 0f) ApplyPitchedLineHeight(lineHeight);
            }

            /// <summary>
            /// The body's font line height at its size, one line measured (again only when the size, weight or face
            /// changes; lane B403's key runs read it too); 0 when it cannot be measured (no panel yet).
            /// </summary>
            private float FontLineHeight()
            {
                if (Body.panel == null) return 0f;
                float size = Body.resolvedStyle.fontSize;
                if (!(size > 0f) || !float.IsFinite(size)) return 0f;
                if (!float.IsNaN(_lineHeight) && Mathf.Abs(size - _measuredSize) <= 0.01f && Heavy == _measuredHeavy
                    && Bare == _measuredBare)
                    return _lineHeight;
                var m = Body.MeasureTextSize("Ag", 0f, VisualElement.MeasureMode.Undefined, 0f,
                    VisualElement.MeasureMode.Undefined);
                if (!(m.y > 0f) || !float.IsFinite(m.y)) return 0f;
                _lineHeight = m.y; _measuredSize = size; _measuredHeavy = Heavy; _measuredBare = Bare;
                return _lineHeight;
            }

            /// <summary>
            /// Lane B403: how far apart the text engine lays the body's lines that begin with <paramref name="lead"/>
            /// (points): the label's own measure of <see cref="PitchLines"/> lines less one, over the lines between.
            /// A one-line measure is a box rounded up to the pixel, and not the lines' advance: in the player at
            /// 100% the font's lines lie 31.2 px apart where that box is 32 px, so badges set a line apart by the
            /// box drifted 0.8 px a line from their glyphs. 0 where it cannot be measured.
            /// </summary>
            private float AdvanceOf(string lead)
            {
                var mode = VisualElement.MeasureMode.Undefined;
                float one = Body.MeasureTextSize(lead + "0", 0f, mode, 0f, mode).y;
                float many = Body.MeasureTextSize(lead + LinesBlock, 0f, mode, 0f, mode).y;
                float advance = (many - one) / (PitchLines - 1);
                return advance > 1f && float.IsFinite(advance) ? advance : 0f;
            }

            private const int PitchLines = 32;
            private static readonly string LinesBlock = BlockOf(PitchLines);

            private static string BlockOf(int lines)
            {
                var sb = new StringBuilder(lines * 2);
                for (int i = 0; i < lines; i++) sb.Append(i == 0 ? "0" : "\n0");
                return sb.ToString();
            }

            /// <summary>
            /// Lane B299: moves the body's text (and the fill over it) down to centre its lines for a font line of
            /// <paramref name="lineHeight"/> points (NaN: back to the top). A translation, so the window's size and
            /// the rows after the body stay where the game's pitch puts them.
            /// </summary>
            internal void ApplyPitchedLineHeight(float lineHeight)
            {
                float want = Pitched ? PitchedLineOffset(Pitch, lineHeight) : 0f;
                if (Mathf.Abs(want - PitchedLineShift) < 0.05f) return;
                PitchedLineShift = want;
                var shift = want > 0f
                    ? new StyleTranslate(new Translate(0f, want))
                    : new StyleTranslate(StyleKeyword.Null);
                Body.style.translate = shift;
                Fill.style.translate = shift;
            }

            /// <summary>Lane B299: how far the body's lines are moved down (points), 0 none.</summary>
            internal float PitchedLineShift { get; private set; }
            private float _lineHeight = float.NaN, _measuredSize;
            private bool _measuredHeavy, _measuredBare;

            internal void Draw()
            {
                Shown = true;
                float opacity = OldStep ? (State == 2 ? 1 : State == 0 ? 0 : 0.65f) : Fade.Opacity;
                if (opacity == _drawn) return;
                _drawn = opacity;
                Panel.style.opacity = opacity;
            }

            internal void HideNow()
            {
                Ui.Show(Panel, false);
                Fade.Reset();
                Shown = false;
                UseFrameRect = false;
                Borderless = false;
                PointAnchor = -1;
                _tight = false;
                AlignBody(false);
                SetBare(false);
                SetSubtitle(false);
                SyncSubtitleScale(1f, -1f);
                SetMore(false);
                ClearRuns();
                SetKeyHint(null, -1);
                _subtitleInput = null;
                SetSpeaker("", 0);
                ResetOpening();
                Openness = -1;
                _drawn = -1;
                _shift = float.NaN;
                PenReach = -1;
                ResetWidthLimit();
                Panel.style.minWidth = DefaultMinWidth;
                SetGamePitch(float.NaN, 0, default);
            }

            private void ResetWidthLimit()
            {
                float share = DefaultShareNow();
                if (_maxWidth < 0 && Mathf.Abs(share - _defaultShare) < 1e-4f) return;
                _maxWidth = -1; _defaultShare = share;
                Panel.style.maxWidth = Length.Percent(share * 100f);
                Panel.style.minWidth = _tight ? 0f : DefaultMinWidth;
            }

            private void ApplyWidthLimit(Vector2 view, float maxWidth)
            {
                // review of lane B167: a text with pen columns may be as wide as the game's frame (its columns' room)
                float columns = ColumnMaxWidth(PenReach, view);
                bool wide = float.IsFinite(columns);
                float defaultMax = wide ? columns : view.x * DefaultShareNow();
                float want = float.IsFinite(maxWidth) && maxWidth < defaultMax ? maxWidth : wide ? columns : -1f;
                if (want < 0) { ResetWidthLimit(); return; }
                if (_maxWidth < 0 || Mathf.Abs(want - _maxWidth) > 0.5f)
                {
                    _maxWidth = want;
                    Panel.style.maxWidth = want;
                    Panel.style.minWidth = _tight ? 0f : Mathf.Min(DefaultMinWidth, want);
                }
            }

            internal void Place()
            {
                var size = Panel.layout.size;
                var view = Root.layout.size;
                if (!Seen || !float.IsFinite(size.x + size.y + view.x + view.y)) return;
                float windowAspect = CurrentWindowAspect();
                bool leftDocked = MapLayers.UiOverlayLeftDocked;
                var at = KeyShown && !UseFrameRect
                    ? AnchorKeyHint(view, size, X, Y, FrameAnchor, windowAspect, Borderless, leftDocked)
                    : Borderless
                        ? AnchorBorderless(view, size, X, Y, FrameAnchor, windowAspect, leftDocked)
                        : UseFrameRect
                            ? AnchorFrame(view, size, FrameX0, FrameY0, FrameX1, FrameY1, FrameAnchor)
                            : IsBlitzAnchor(PointAnchor) ? AnchorPoint(view, size, X, Y, PointAnchor)
                            : Anchor(view, size, X, Y);
                // lane B167: a right-anchored bare name tag kept a little off its row's first digit
                // (lane B216: both looks)
                if (!Borderless && !UseFrameRect && IsBlitzAnchor(PointAnchor))
                    at.x = Mathf.Max(EdgeMargin, at.x - BareNameGap(Bare, PointAnchor));
                // lane B282: bigger bottom battle subtitles grow upward from the game's bottom edge
                if (UseFrameRect && Subtitle && _appliedScale > 1.0001f && FrameAnchor == 4 && FrameY1 >= 340f)
                {
                    float bottom = Mathf.Min(view.y - EdgeMargin, FrameY1 * (view.y / 416f));
                    if (at.y + size.y > bottom) at.y = Mathf.Max(EdgeMargin, bottom - size.y);
                }
                float maxWidth = float.PositiveInfinity;
                if (UseFrameRect && _partyRect != null)
                    at = ClearObstacle(view, size, at, _partyRect(), out maxWidth);
                if (!UseFrameRect && Subtitle && _skipFmvRect != null)
                {
                    at = ClearLeftObstacle(view, size, at, _skipFmvRect(), out float leftMax);
                    if (leftMax < maxWidth) maxWidth = leftMax;
                }
                ApplyWidthLimit(view, maxWidth);
                SyncTight();
                bool snapped = Subtitle && Mathf.Abs(_appliedScale - 1f) > 1e-4f && _appliedPx > 0f;
                if (snapped)
                {
                    at.x = SubtitleScale.SnapToPixel(at.x, _appliedPx);
                    at.y = SubtitleScale.SnapToPixel(at.y, _appliedPx);
                }
                PlacedBox = new Rect(at, size);
                if (Bare && !float.IsNaN(_shift)) at.y += _shift;
                if (Panel.style.left.keyword != StyleKeyword.Undefined
                    || Mathf.Abs(Panel.style.left.value.value - at.x) > 0.05f)
                    Panel.style.left = at.x;
                // Lane B403: a subtitle's top lies on its text's pixel grid, and the layout rounds the window's height
                // to whole points from the fraction of that top. A line whose height is not whole points rounds one
                // point taller on one grid position than on the next, so placed from that rounded height its anchor
                // would move it to the other position, and back, for ever (Unity's "Layout update is struggling").
                // A moved subtitle takes the first one-point change of its rounded height as that rounding, and keeps
                // its top until more than that moves it.
                float top = at.y;
                bool away = Panel.style.top.keyword == StyleKeyword.Undefined
                    || Mathf.Abs(Panel.style.top.value.value - top) > 0.05f;
                bool rounding = snapped && size.y != _placedHeight && Mathf.Abs(size.y - _placedHeight) <= 1.01f;
                _keeps = (_keeps || (_fresh && rounding)) && snapped;
                _fresh = false;
                if (away && !(_keeps && rounding && Mathf.Abs(top - _placedTop) <= 2.01f))
                {
                    Panel.style.top = top;
                    _placedTop = top;
                    _placedHeight = size.y;
                    _fresh = true;
                    _keeps = false;
                }
            }
        }
    }
}
