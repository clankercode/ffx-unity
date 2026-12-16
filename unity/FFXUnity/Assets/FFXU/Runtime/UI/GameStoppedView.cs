// FFXU (lane B220, farplane-stop): recovery screen shown when the native game thread stops for any reason.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Pure rules for the stopped-game recovery screen, its relaunch command line, and stopped-state refusals.
    /// No Unity UI objects required: directly testable in EditMode.
    /// </summary>
    internal static class GameStoppedRules
    {
        internal enum RecoveryAction
        {
            LoadSave = 0,
            ReturnToTitle = 1,
            CopyReport = 2,
            Quit = 3,
        }

        internal static readonly string[] ActionLabels =
        {
            "Load a save",
            "Return to title",
            "Copy report",
            "Quit",
        };

        internal const string StoppedLabel = "The game stopped";
        internal const string SaveRefusalMessage = "Saving is unavailable: the game stopped.";

        /// <summary>Strips redundant host prefixes and keeps a concise single-line headline.</summary>
        internal static string CleanReason(string? reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) return "unknown reason";
            string text = reason.Trim();
            const string prefix = "native game stopped:";
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                text = text.Substring(prefix.Length).Trim();
            int nl = text.IndexOfAny(new[] { '\r', '\n' });
            if (nl >= 0) text = text.Substring(0, nl).Trim();
            return text.Length > 0 ? text : "unknown reason";
        }

        internal static string FormatHeadline(string? reason) =>
            $"The game stopped: {CleanReason(reason)}";

        /// <summary>The longest reason the screen's headline shows (two lines of its type in the narrowest panel).</summary>
        internal const int HeadlineReasonMax = 80;

        /// <summary>
        /// The headline's reason (lane B266): the reason without the native caller chain (<c>called from a &lt;- b ...</c>)
        /// or its <c>, an import</c> tag, cut to <see cref="HeadlineReasonMax"/> characters. The whole reason stays in the
        /// report (<see cref="BuildReport"/>), which the screen's report box shows and Copy report copies.
        /// </summary>
        internal static string ShortReason(string? reason)
        {
            string text = CleanReason(reason);
            int chain = text.IndexOf(" called from ", StringComparison.Ordinal);
            if (chain < 0) chain = text.IndexOf(" <- ", StringComparison.Ordinal);
            if (chain > 0) text = text.Substring(0, chain).TrimEnd();
            text = text.Replace(", an import)", ")");
            if (text.Length > HeadlineReasonMax) text = text.Substring(0, HeadlineReasonMax - 1).TrimEnd() + "…";
            return text;
        }

        /// <summary>The screen's headline: "The game stopped: " and <see cref="ShortReason"/>.</summary>
        internal static string ShortHeadline(string? reason) => $"The game stopped: {ShortReason(reason)}";

        /// <summary>The report box's least height (panel units): a few lines of the report always show.</summary>
        internal const float MinDetailHeight = 40f;

        /// <summary>
        /// The screen's layout rule (lane B266), on the laid-out rectangles (panel units, one space): the panel inside the
        /// screen; every button, the status line and the key hints wholly inside the panel; no two of them overlapping,
        /// nor the headline or the report box; the report box (when shown) at least <see cref="MinDetailHeight"/> tall.
        /// Empty when the layout is right; otherwise one line per fault.
        /// </summary>
        internal static List<string> LayoutProblems(Rect screen, Rect panel, Rect headline, Rect? detail, Rect[] buttons,
            Rect status, Rect help)
        {
            var problems = new List<string>();
            const float slack = 0.5f;
            bool Inside(Rect outer, Rect inner) =>
                inner.xMin >= outer.xMin - slack && inner.yMin >= outer.yMin - slack
                && inner.xMax <= outer.xMax + slack && inner.yMax <= outer.yMax + slack;
            bool Overlap(Rect a, Rect b) =>
                a.width > 0 && a.height > 0 && b.width > 0 && b.height > 0
                && a.xMin < b.xMax - slack && b.xMin < a.xMax - slack && a.yMin < b.yMax - slack && b.yMin < a.yMax - slack;
            string R(Rect r) => FormattableString.Invariant($"({r.x:F0},{r.y:F0} {r.width:F0}x{r.height:F0})");
            if (!Inside(screen, panel)) problems.Add($"panel {R(panel)} runs off the screen {R(screen)}");
            var parts = new List<(string Name, Rect Rect)> { ("headline", headline) };
            if (detail is { } d)
            {
                parts.Add(("report box", d));
                if (d.height < MinDetailHeight - slack) problems.Add($"report box {R(d)} is under {MinDetailHeight:F0} tall");
            }
            for (int i = 0; i < buttons.Length; i++) parts.Add(($"button {i}", buttons[i]));
            parts.Add(("status", status));
            parts.Add(("key hints", help));
            foreach (var (name, rect) in parts)
            {
                if (name == "status" && rect.height <= 0) continue;
                if (rect.width <= 0 || rect.height <= 0) problems.Add($"{name} {R(rect)} has no size");
                else if (!Inside(panel, rect)) problems.Add($"{name} {R(rect)} is not wholly inside the panel {R(panel)}");
            }
            for (int i = 0; i < parts.Count; i++)
                for (int j = i + 1; j < parts.Count; j++)
                    if (Overlap(parts[i].Rect, parts[j].Rect))
                        problems.Add($"{parts[i].Name} {R(parts[i].Rect)} overlaps {parts[j].Name} {R(parts[j].Rect)}");
            return problems;
        }

        /// <summary>
        /// The layout rule on a laid-out stopped screen (<paramref name="layer"/>, the <c>game-stopped-layer</c>), its parts
        /// found by name, plus the headline's two-line limit. Empty when right.
        /// </summary>
        internal static List<string> LayoutProblems(VisualElement layer)
        {
            var panel = layer.Q("game-stopped-panel");
            var headline = layer.Q<Label>("game-stopped-headline");
            var detail = layer.Q("game-stopped-detail-box");
            var status = layer.Q("game-stopped-status");
            var help = layer.Q("game-stopped-help");
            if (panel == null || headline == null || detail == null || status == null || help == null)
                return new List<string> { "a part of the stopped screen is missing" };
            var buttons = new Rect[ActionLabels.Length];
            for (int i = 0; i < buttons.Length; i++) buttons[i] = layer.Q("game-stopped-action-" + i)?.worldBound ?? default;
            Rect? box = detail.resolvedStyle.display == DisplayStyle.None ? null : detail.worldBound;
            var problems = LayoutProblems(layer.worldBound, panel.worldBound, headline.worldBound, box, buttons,
                status.worldBound, help.worldBound);
            float size = headline.resolvedStyle.fontSize > 0 ? headline.resolvedStyle.fontSize : 22f;
            if (headline.layout.height > size * 2.9f)
                problems.Add(FormattableString.Invariant(
                    $"headline is {headline.layout.height:F0} tall: more than two lines of {size:F0}"));
            return problems;
        }

        /// <summary>Builds a plain-text report suitable for clipboard copy or bug filing.</summary>
        internal static string BuildReport(string? reason, string? details, Snapshot? snapshot, string? buildLine)
        {
            var sb = new StringBuilder();
            sb.AppendLine(FormatHeadline(reason));
            if (!string.IsNullOrWhiteSpace(buildLine))
                sb.AppendLine($"Build: {buildLine.Trim()}");
            if (snapshot != null)
            {
                var w = snapshot.World;
                sb.AppendLine($"Place: map {w.Map} ({w.Level}), previous {w.PreviousMap}, entrance {w.Entrance}, story {w.Story}, update {snapshot.Update}");
                sb.AppendLine($"Mode: {(w.Battle ? "battle" : "field")}, {(w.PlayerControl ? "player control" : "script control")}, event {w.Event}");
            }
            if (!string.IsNullOrWhiteSpace(details))
            {
                sb.AppendLine();
                sb.AppendLine("Details:");
                sb.AppendLine(details.Trim());
            }
            return sb.ToString().TrimEnd();
        }

        // One-shot / test flags stripped when relaunching into a save or the title screen.
        private static readonly string[] StripPrefixes =
        {
            "--devsave",
            "--loadpack",
            "--stop-game-at",
            "--selftest",
            "--warp",
            "--pose-",
            "--shot",
            "--bench",
            "--ux-shots",
            "--world-frame-times",
            "--skip-opening",
        };

        /// <summary>
        /// Computes relaunch arguments for the standalone player from <paramref name="currentArgs"/> (which may include
        /// argv[0] at index 0). Preserves persistent flags (<c>--game-dir</c>, <c>--documents</c>, <c>--data-dir</c>,
        /// <c>--look</c>, <c>--language</c>, etc.), strips one-shot flags, and appends either <c>--loadpack</c> (when
        /// <paramref name="savePath"/> is provided) or <c>--skip-opening</c> (Return to title). The relaunch skips
        /// the welcome, so it must name the game folder itself: <paramref name="gameDirectory"/> (the folder this run
        /// used) goes on the command line unless a kept <c>--game-dir=</c> or the environment's
        /// <paramref name="gameFolderVariable"/> (<c>FFX_GAME_DIR</c>) already names one.
        /// </summary>
        internal static string[] BuildRelaunchArgs(string[]? currentArgs, string? savePath, bool classicBook,
            string? gameDirectory = null, string? gameFolderVariable = null)
        {
            var kept = new List<string>();
            if (currentArgs != null)
            {
                // Skip argv[0] (executable path) if it does not look like a flag.
                int start = currentArgs.Length > 0 && !currentArgs[0].StartsWith("-", StringComparison.Ordinal) ? 1 : 0;
                for (int i = start; i < currentArgs.Length; i++)
                {
                    string arg = currentArgs[i];
                    if (string.IsNullOrEmpty(arg)) continue;
                    if (ShouldStrip(arg)) continue;
                    kept.Add(arg);
                }
            }
            // A run that took its folder from the welcome has no --game-dir to keep, and the relaunch skips the
            // welcome: without the folder it is a tool run that boots nothing (GameHost.Start).
            if (!NamesGameFolder(kept, gameFolderVariable) && !string.IsNullOrWhiteSpace(gameDirectory))
                kept.Add("--game-dir=" + gameDirectory);
            if (!string.IsNullOrWhiteSpace(savePath))
            {
                kept.Add("--loadpack=" + savePath);
                kept.Add("--loadpack-book=" + (classicBook ? "classic" : "anywhere"));
            }
            else
            {
                kept.Add("--skip-opening");
            }
            return kept.ToArray();
        }

        private static bool NamesGameFolder(List<string> kept, string? gameFolderVariable) =>
            !string.IsNullOrEmpty(gameFolderVariable)
            || kept.Exists(arg => arg.StartsWith("--game-dir=", StringComparison.OrdinalIgnoreCase));

        private static bool ShouldStrip(string arg)
        {
            for (int i = 0; i < StripPrefixes.Length; i++)
                if (arg.StartsWith(StripPrefixes[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// The environment this process was started with, taken by the host (<c>GameHost.StartGame</c>) before it
        /// sets the core's variables from the command line. A relaunch gets this, not the process's environment as it
        /// is now: the one-shot flags are not carried over, and a new player that inherited their variables would run
        /// them again (FFXU_STOP_GAME_AT from --stop-game-at stops the game a second later, over and over).
        /// </summary>
        internal static IDictionary? LaunchEnvironment { get; set; }

        /// <summary>Starts the player. <see cref="TryRelaunch"/> does; tests and self-tests intercept it.</summary>
        internal delegate (bool Ok, string Message) Relauncher(string exe, string[] args, IDictionary<string, string?> environment);

        /// <summary>The environment a relaunch starts with: the launch's when the host took it, else this process's.</summary>
        internal static Dictionary<string, string?> RelaunchEnvironment(IDictionary? atLaunch)
        {
            var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in atLaunch ?? Environment.GetEnvironmentVariables())
                if (entry.Key is string name && entry.Value is string value) environment[name] = value;
            return environment;
        }

        /// <summary>
        /// Relaunches the standalone player executable with <paramref name="args"/> and the launch environment. In
        /// the Unity Editor, returns a clear refusal explaining that the native core runs once per process.
        /// </summary>
        internal static (bool Ok, string Message) TryRelaunch(string[] args, Relauncher? launcherOverride = null)
        {
            IDictionary<string, string?> environment = RelaunchEnvironment(LaunchEnvironment);
            if (launcherOverride != null)
                return launcherOverride(ResolveExecutablePath(), args, environment);
#if UNITY_EDITOR
            return (false, "Cannot restart the native game inside the Unity Editor (the core runs once per process). Stop Play Mode and restart the Editor.");
#else
            string exe = ResolveExecutablePath();
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                return (false, "Could not locate the FFX Unity executable to restart.");
            try
            {
                var info = new ProcessStartInfo
                {
                    FileName = exe,
                    UseShellExecute = false,
                };
                for (int i = 0; i < args.Length; i++)
                    info.ArgumentList.Add(args[i]);
                info.Environment.Clear();
                foreach (var pair in environment)
                    info.Environment[pair.Key] = pair.Value;
                Process.Start(info);
                // as the pause menu's Quit: over a movie its decoder is stopped first (lane B226's review)
                FFXU.Runtime.Media.MovieView.Quit();
                return (true, "Restarting FFX Unity…");
            }
            catch (Exception e)
            {
                return (false, $"Could not restart FFX Unity: {e.Message}");
            }
#endif
        }

        private static string ResolveExecutablePath()
        {
            try
            {
                var main = Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(main)) return main;
            }
            catch (Exception) { }
            var argv = Environment.GetCommandLineArgs();
            return argv.Length > 0 ? argv[0] : "";
        }
    }

    /// <summary>
    /// Full-screen recovery screen shown whenever the native game thread ends unexpectedly:
    /// "The game stopped: &lt;reason&gt;", with Load a save, Return to title, Copy report, and Quit.
    /// Works with keyboard, mouse, and gamepad in both Modern and Classic looks.
    /// </summary>
    internal sealed class GameStoppedView : VisualElement
    {
        /// <summary>Lane B453: the key help as key badges (keyboard, Xbox-style pad, PlayStation pad), built once (was a
        /// "[Arrows] Select    [Enter] Confirm" text line).</summary>
        private static readonly KeyHint[][] Hints =
        {
            new[]
            {
                new KeyHint("Arrows", "Select"), new KeyHint("PgUp / PgDn", "Scroll"), new KeyHint(KeyBadgeRow.Enter, "Confirm"),
                new KeyHint(KeyBadgeRow.Esc, "Menu"), new KeyHint("F10", "Settings"), new KeyHint("Insert", "Bug report"),
            },
            new[]
            {
                new KeyHint(KeyBadgeRow.DPad, "Select"), new KeyHint("R stick", "Scroll"),
                new KeyHint(KeyBadgeRow.PadSouth(false), "Confirm"), new KeyHint(ButtonGlyphs.PadName(0x20, false), "Menu"),
            },
            new[]
            {
                new KeyHint(KeyBadgeRow.DPad, "Select"), new KeyHint("R stick", "Scroll"),
                new KeyHint(KeyBadgeRow.PadSouth(true), "Confirm"), new KeyHint(ButtonGlyphs.PadName(0x20, true), "Menu"),
            },
        };

        /// <summary>Below this layer height (panel units) the four actions sit two by two (lane B266).</summary>
        internal const float CompactHeight = 600f;
        private const float HeadlineFontSize = 22f;

        private readonly VisualElement _panel, _actionsBox;
        private readonly ScrollView _detailBox;
        private readonly Label _headline, _detail, _status;
        private readonly KeyBadgeRow _help;
        private readonly Button[] _buttons;
        private int _cursor;
        private bool _open, _classic, _pad, _playStation, _compact;

        internal event Action? LoadSaveRequested;
        internal event Action? ReturnToTitleRequested;
        internal event Action? CopyReportRequested;
        internal event Action? QuitRequested;

        internal bool Open => _open;
        internal bool IsClassic => _classic;
        internal int Cursor => _cursor;
        internal string HeadlineText => _headline.text;
        internal string DetailText => _detail.text;
        internal string StatusText => _status.text;
        internal string HelpText => _help.Text;
        internal int ButtonCount => _buttons.Length;
        internal string ButtonText(int index) => index >= 0 && index < _buttons.Length ? _buttons[index].text : "";
        /// <summary>The actions sit two by two (a short layer: a short window or a large UI scale).</summary>
        internal bool Compact => _compact;

        internal GameStoppedView()
        {
            name = "game-stopped-layer";
            AddToClassList("ui-dimmer");
            style.position = Position.Absolute;
            style.left = 0; style.right = 0; style.top = 0; style.bottom = 0;
            style.display = DisplayStyle.None;
            pickingMode = PickingMode.Position;

            // Stop UI Toolkit default navigation so keyboard/pad input is never double-handled.
            RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            var area = SafeArea.Create(this, SafeAreaRole.Menu);
            area.style.justifyContent = Justify.Center;
            area.style.alignItems = Align.Center;

            _panel = new VisualElement { name = "game-stopped-panel", pickingMode = PickingMode.Position };
            _panel.AddToClassList("ui-panel");
            // lane B266: the panel never runs off the screen; only the report box gives up height when it is short
            _panel.style.width = 760;
            _panel.style.maxWidth = Length.Percent(92);
            _panel.style.maxHeight = Length.Percent(92);
            _panel.style.flexDirection = FlexDirection.Column;
            _panel.style.flexShrink = 1;
            _panel.style.paddingLeft = 28; _panel.style.paddingRight = 28;
            _panel.style.paddingTop = 24; _panel.style.paddingBottom = 20;
            _panel.style.borderTopWidth = 3;
            _panel.style.borderBottomWidth = 1;
            _panel.style.borderLeftWidth = 1;
            _panel.style.borderRightWidth = 1;
            _panel.style.borderTopLeftRadius = 4; _panel.style.borderTopRightRadius = 4;
            _panel.style.borderBottomLeftRadius = 4; _panel.style.borderBottomRightRadius = 4;
            area.Add(_panel);

            _headline = new Label { name = "game-stopped-headline", enableRichText = false, pickingMode = PickingMode.Ignore };
            // one short line (two at most): the caller chain is in the report box, not here (lane B266)
            _headline.style.fontSize = HeadlineFontSize;
            _headline.style.unityFontStyleAndWeight = FontStyle.Bold;
            _headline.style.whiteSpace = WhiteSpace.Normal;
            _headline.style.marginBottom = 10;
            _headline.style.flexShrink = 0;
            _panel.Add(_headline);

            // the whole report, scrolled with the mouse wheel; it takes the height the rest leaves (lane B266)
            _detailBox = new ScrollView(ScrollViewMode.Vertical) { name = "game-stopped-detail-box" };
            _detailBox.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _detailBox.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _detailBox.focusable = false;
            _detailBox.style.paddingLeft = 12; _detailBox.style.paddingRight = 12;
            _detailBox.style.paddingTop = 8; _detailBox.style.paddingBottom = 8;
            _detailBox.style.marginBottom = 12;
            _detailBox.style.borderTopWidth = 1; _detailBox.style.borderBottomWidth = 1;
            _detailBox.style.borderLeftWidth = 1; _detailBox.style.borderRightWidth = 1;
            _detailBox.style.borderTopLeftRadius = 3; _detailBox.style.borderTopRightRadius = 3;
            _detailBox.style.borderBottomLeftRadius = 3; _detailBox.style.borderBottomRightRadius = 3;
            _detailBox.style.flexGrow = 1;
            _detailBox.style.flexShrink = 1;
            _detailBox.style.minHeight = GameStoppedRules.MinDetailHeight;
            _panel.Add(_detailBox);

            _detail = new Label { name = "game-stopped-detail", enableRichText = false, pickingMode = PickingMode.Ignore };
            _detail.style.fontSize = 14;
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detailBox.Add(_detail);
            FfxuKeys.DisableFocusRecursive(_detailBox);

            _actionsBox = new VisualElement { name = "game-stopped-actions", pickingMode = PickingMode.Ignore };
            _actionsBox.style.flexDirection = FlexDirection.Column;
            _actionsBox.style.flexShrink = 0;
            _actionsBox.style.marginBottom = 8;
            _panel.Add(_actionsBox);

            _buttons = new Button[GameStoppedRules.ActionLabels.Length];
            for (int i = 0; i < _buttons.Length; i++)
            {
                int index = i;
                var button = new Button(() => Activate(index))
                {
                    name = "game-stopped-action-" + i,
                    text = GameStoppedRules.ActionLabels[i],
                    focusable = false,
                };
                button.AddToClassList("ui-row");
                button.style.height = 44;
                button.style.flexShrink = 0;
                button.style.marginBottom = 6;
                button.style.marginLeft = 0;
                button.style.marginRight = 0;
                button.style.paddingLeft = 16;
                button.style.paddingRight = 16;
                button.style.fontSize = 18;
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                button.style.borderTopWidth = 1; button.style.borderBottomWidth = 1;
                button.style.borderLeftWidth = 1; button.style.borderRightWidth = 1;
                button.style.borderTopLeftRadius = 3; button.style.borderTopRightRadius = 3;
                button.style.borderBottomLeftRadius = 3; button.style.borderBottomRightRadius = 3;
                button.RegisterCallback<PointerEnterEvent>(_ => SetCursor(index));
                _buttons[i] = button;
                _actionsBox.Add(button);
            }

            _status = new Label { name = "game-stopped-status", enableRichText = false, pickingMode = PickingMode.Ignore };
            _status.style.fontSize = 15;
            _status.style.minHeight = 22;
            _status.style.whiteSpace = WhiteSpace.Normal;
            _status.style.marginBottom = 6;
            _status.style.flexShrink = 0;
            _panel.Add(_status);

            _help = new KeyBadgeRow(_panel, "game-stopped-help", 6);
            _help.Root.name = "game-stopped-help";
            _help.Root.style.paddingTop = 8;
            _help.Root.style.borderTopWidth = 1;
            _help.Root.style.flexShrink = 0;
            _help.Show(Hints[0]);

            RegisterCallback<GeometryChangedEvent>(e => SetCompact(e.newRect.height > 0 && e.newRect.height < CompactHeight));
            SyncLook(false);
        }

        internal void ShowStopped(string? reason, string? details, bool classic)
        {
            _open = true;
            _cursor = 0;
            _headline.text = GameStoppedRules.ShortHeadline(reason);
            string detailText = string.IsNullOrWhiteSpace(details) ? "" : details.Trim();
            _detail.text = detailText;
            _detailBox.scrollOffset = Vector2.zero;
            _detailBox.style.display = detailText.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _status.text = "";
            SyncLook(classic);
            UpdateSelectionVisuals();
            UpdateHelp();
            style.display = DisplayStyle.Flex;
        }

        internal void Hide()
        {
            _open = false;
            style.display = DisplayStyle.None;
        }

        internal void SetStatus(string? message)
        {
            _status.text = message ?? "";
        }

        internal void SyncLook(bool classic)
        {
            _classic = classic;
            EnableInClassList("game-stopped-classic", classic);
            EnableInClassList("game-stopped-modern", !classic);
            if (classic)
            {
                // Classic FFX blue window with warm gold frame.
                style.backgroundColor = new Color(0.015f, 0.03f, 0.09f, 0.90f);
                _panel.style.backgroundColor = new Color(0.05f, 0.11f, 0.30f, 0.96f);
                SetBorder(_panel, new Color(0.78f, 0.70f, 0.43f, 1f), new Color(0.95f, 0.85f, 0.52f, 1f));
                _headline.style.color = new Color(1f, 0.96f, 0.82f, 1f);
                _detailBox.style.backgroundColor = new Color(0.03f, 0.06f, 0.18f, 0.92f);
                SetBorder(_detailBox, new Color(0.45f, 0.52f, 0.75f, 0.8f));
                _detail.style.color = new Color(0.86f, 0.91f, 1f, 1f);
                _status.style.color = new Color(1f, 0.88f, 0.52f, 1f);
                _help.Root.style.color = new Color(0.75f, 0.84f, 0.98f, 1f);
                _help.Root.style.borderTopColor = new Color(0.45f, 0.52f, 0.75f, 0.7f);
            }
            else
            {
                // Modern FFXU teal-glass shell matching pc-menu.uss.
                style.backgroundColor = new Color(0.024f, 0.082f, 0.11f, 0.88f);
                _panel.style.backgroundColor = new Color(0.063f, 0.173f, 0.220f, 0.97f);
                SetBorder(_panel, new Color(0.298f, 0.467f, 0.478f, 1f), new Color(0.529f, 0.808f, 0.753f, 1f));
                _headline.style.color = new Color(0.945f, 0.914f, 0.804f, 1f);
                _detailBox.style.backgroundColor = new Color(0.035f, 0.118f, 0.157f, 0.92f);
                SetBorder(_detailBox, new Color(0.298f, 0.467f, 0.478f, 0.85f));
                _detail.style.color = new Color(0.812f, 0.890f, 0.867f, 1f);
                _status.style.color = new Color(0.953f, 0.780f, 0.529f, 1f);
                _help.Root.style.color = new Color(0.675f, 0.878f, 0.831f, 1f);
                _help.Root.style.borderTopColor = new Color(0.298f, 0.467f, 0.478f, 0.85f);
            }
            UpdateSelectionVisuals();
        }

        internal void SetDevice(bool pad, bool playStation)
        {
            if (_pad == pad && _playStation == playStation) return;
            _pad = pad;
            _playStation = playStation;
            UpdateHelp();
        }

        internal void HandleInput(in PauseView.MenuKeys keys, bool playStation = false)
        {
            if (!_open) return;
            if (keys.View || keys.Pad != 0) SetDevice(true, playStation);
            else if (keys.AnyKey) SetDevice(false, false);

            int n = _buttons.Length;
            // lane B266: in the 2x2 grid Up/Down move a row and Left/Right a column; in the column every arrow steps
            if (_compact && (keys.Up || keys.Down)) SetCursor((_cursor + 2) % n);
            else if (keys.Up || keys.Left) SetCursor((_cursor + n - 1) % n);
            else if (keys.Down || keys.Right || keys.Toggle) SetCursor((_cursor + 1) % n);

            if (keys.Confirm) Activate(_cursor);
        }

        /// <summary>Scrolls the report box by <paramref name="pages"/> of its visible height (PgUp/PgDn, right stick).</summary>
        internal void ScrollReport(float pages)
        {
            if (!_open || pages == 0f) return;
            float view = _detailBox.contentViewport.layout.height;
            if (float.IsNaN(view) || view <= 0f) view = 100f;
            Vector2 at = _detailBox.scrollOffset;
            _detailBox.scrollOffset = new Vector2(at.x, at.y + pages * view * 0.9f);
        }

        internal float ReportScrollY => _detailBox.scrollOffset.y;

        internal void SetCursor(int index)
        {
            if (index < 0 || index >= _buttons.Length) return;
            _cursor = index;
            UpdateSelectionVisuals();
        }

        internal void Activate(int index)
        {
            if (!_open || index < 0 || index >= _buttons.Length) return;
            SetCursor(index);
            switch ((GameStoppedRules.RecoveryAction)index)
            {
                case GameStoppedRules.RecoveryAction.LoadSave: LoadSaveRequested?.Invoke(); break;
                case GameStoppedRules.RecoveryAction.ReturnToTitle: ReturnToTitleRequested?.Invoke(); break;
                case GameStoppedRules.RecoveryAction.CopyReport: CopyReportRequested?.Invoke(); break;
                case GameStoppedRules.RecoveryAction.Quit: QuitRequested?.Invoke(); break;
            }
        }

        /// <summary>Two by two on a short layer, one under another otherwise (lane B266).</summary>
        internal void SetCompact(bool compact)
        {
            if (_compact == compact) return;
            _compact = compact;
            _actionsBox.style.flexDirection = compact ? FlexDirection.Row : FlexDirection.Column;
            _actionsBox.style.flexWrap = compact ? Wrap.Wrap : Wrap.NoWrap;
            _actionsBox.style.justifyContent = compact ? Justify.SpaceBetween : Justify.FlexStart;
            for (int i = 0; i < _buttons.Length; i++)
                _buttons[i].style.width = compact ? Length.Percent(49) : StyleKeyword.Auto;
        }

        private void UpdateHelp()
        {
            _help.Show(Hints[_pad ? _playStation ? 2 : 1 : 0]);
        }

        private void UpdateSelectionVisuals()
        {
            for (int i = 0; i < _buttons.Length; i++)
            {
                bool selected = i == _cursor;
                var b = _buttons[i];
                b.EnableInClassList("ui-row-selected", selected);
                if (_classic)
                {
                    b.style.backgroundColor = selected
                        ? new Color(0.14f, 0.28f, 0.62f, 0.98f)
                        : new Color(0.07f, 0.14f, 0.36f, 0.90f);
                    SetBorder(b, selected ? new Color(1f, 0.88f, 0.48f, 1f) : new Color(0.42f, 0.50f, 0.75f, 0.75f));
                    b.style.color = selected ? new Color(1f, 0.98f, 0.85f, 1f) : new Color(0.90f, 0.94f, 1f, 1f);
                }
                else
                {
                    b.style.backgroundColor = selected
                        ? new Color(0.153f, 0.325f, 0.357f, 0.98f)
                        : new Color(0.110f, 0.255f, 0.294f, 0.92f);
                    SetBorder(b, selected ? new Color(0.953f, 0.780f, 0.529f, 1f) : new Color(0.298f, 0.467f, 0.478f, 0.9f));
                    b.style.color = selected ? new Color(0.98f, 0.96f, 0.88f, 1f) : new Color(0.957f, 0.961f, 0.925f, 1f);
                }
                b.text = (selected ? "▸  " : "    ") + GameStoppedRules.ActionLabels[i];
            }
        }

        private static void SetBorder(VisualElement e, Color color, Color? top = null)
        {
            e.style.borderTopColor = top ?? color;
            e.style.borderBottomColor = color;
            e.style.borderLeftColor = color;
            e.style.borderRightColor = color;
        }
    }
}
