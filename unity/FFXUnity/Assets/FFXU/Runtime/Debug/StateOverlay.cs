// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/DebugView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: UI Toolkit and managed snapshot inspector.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    public sealed class StateOverlay : MonoBehaviour
    {
        private GameObject? _layer;
        private PanelSettings? _panel;
        private Label? _summary, _body, _status;
        private DropdownField? _snapshotField;
        private StringBuilder _text = new();
        private readonly Dictionary<Type, FieldInfo[]> _fields = new();
        private string _page = "Actors", _section = "World", _response = "";
        private bool _compact, _full, _held, _request, _battleAsked, _devSaveAsked, _winAsked, _automation;
        /// <summary>Lane B545: the answers the shared drain (<see cref="RequestAnswers"/>) handed over for the panel's
        /// next poll (it polls four times a second; bounded).</summary>
        private readonly List<string> _answers = new List<string>();
        /// <summary>F12's own hold on the game (lane B31): through <see cref="GameHost.HoldPause(object, bool)"/>, so
        /// releasing it never unpauses a hold of the Free camera, the operations menu's Pause row or the room map.</summary>
        private static readonly PauseHolds.Owner PauseOwner = new PauseHolds.Owner("F12's Pause updates");
        /// <summary>The F12 developer tools are open (they take clicks: the cursor shows, <see cref="UI.CursorPolicy"/>).</summary>
        internal static bool FullOpen { get; private set; }
        private double _next, _requestDeadline;
        private long _requestUpdate;
        private int _saveNoticeSeq;
        /// <summary>The Snapshot page's text is bounded (the owner, 2026-12-04: Snapshot › Actors took about a second a
        /// frame, every bone's 16 floats on their own line for every actor). Lists show <see cref="ListPreview"/> records
        /// unless one is picked by index; numeric arrays print on one line; the whole page stops at <see cref="MaxLines"/>.</summary>
        private const int MaxLines = 400, ListPreview = 3, MaxNumbers = 16;
        // Lane B111: the page's limits (the constants above); a bug report's dump raises them for one call (DumpAll)
        private int _maxLines = MaxLines, _preview = ListPreview;
        private int _lines, _pick = -1;
        private string _shown = "";
        private IntegerField? _pickField;

        private void Awake()
        {
            _automation = GameSettings.Arg("bench") != null || GameSettings.Arg("shot") != null;
            RequestAnswers.Add(OnAnswers, PanelKinds); // lane B545, review B545: the panel's answers come through
            // the shared drain, and only the panel's kinds reach it
            // lane B44: F12's panel in the debug launcher (~)
            DebugTools.LauncherEntries.Add("developer", "Developer panel (F12)", "Actors, the snapshot, developer saves, battles and native speed.",
                () => { if (GameHost.Instance is { } host && !_full) SetMode(host, false, true); },
                () => _automation ? "not in a --bench or --shot run" : null);
        }

        private void Update()
        {
            if (_automation) return;
            var host = GameHost.Instance;
            if (host == null || host.Game is not { } game) return;
            var keys = Keyboard.current;
            if (!BugReports.Active && !ModKeys.TextInputFocused && host.Focused && FfxuKeys.Pressed(keys, FfxuAction.DeveloperPanel))
            {
                bool shift = keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed;
                SetMode(host, shift && !_compact, !shift && !_full);
            }
            if (_compact || _full) DevPanelScale.Apply(_panel, Screen.width, Screen.height);
            double now = Time.realtimeSinceStartupAsDouble;
            if ((!_compact && !_full && !_request) || now < _next) return;
            _next = now + .25;
            if (_request)
            {
                // Lane B545: a frame's answers come through the shared drain (the --battle-win shortcut and the host
                // read the same one); only this panel's own are taken as its response.
                RequestAnswers.Pump(game.RequestResults, Time.frameCount);
                bool started = false;
                foreach (var response in _answers)
                {
                    if (!OwnAnswer(response, _winAsked, _devSaveAsked, _battleAsked)) continue; // another caller's answer
                    if (_devSaveAsked && response.StartsWith("battle leave:", StringComparison.Ordinal))
                    {
                        SetStatus(response);
                        continue;
                    }
                    SetStatus(response);
                    _request = false;
                    if (_devSaveAsked)
                    {
                        _devSaveAsked = false;
                        if (response.StartsWith("err", StringComparison.Ordinal)) Saves.LoadCover.Fail();
                    }
                    started = _battleAsked && BattleStarted(response);
                }
                _answers.Clear();
                if (_request && now > _requestDeadline)
                {
                    _request = false;
                    if (_devSaveAsked) { _devSaveAsked = false; Saves.LoadCover.Fail(); }
                    SetStatus(NoResult(_requestUpdate, host.View.Current?.Update ?? -1L));
                }
                // The open panel holds the player's keys, so a battle started from it could not be played. It closes
                // once the battle runs; a request that failed leaves it open with the reason.
                if (started && _full) SetMode(host, false, false);
            }
            if (!_compact && !_full) return;
            if (_full && UI.Ui.Instance is { } ui && ui.SaveNoticeSeq != _saveNoticeSeq)
            {
                _saveNoticeSeq = ui.SaveNoticeSeq;
                SetStatus(ui.SaveNotice);
            }
            if (host.View.Current is not { } s) { _summary!.text = "Waiting for game state"; return; }
            var w = s.World;
            _summary!.text = $"Map {w.Map}  {w.Level}\nEntrance {w.Entrance}   ·   Story {w.Story}   ·   Update {s.Update}\n"
                + (!game.IsRunning ? $"GAME STOPPED: {host.StoppedReason}" : $"{(w.Battle ? "Battle" : "Field")}   ·   {(w.PlayerControl ? "Player control" : "Script control")}   ·   {game.Speed:G}×")
                + (game.IsRunning && game.IsPaused ? "   ·   Native updates parked" : "") + $"\n{s.Actors.Count} actors   ·   Game time {s.GameTime:F2} s"
                + (HostMemoryWatch.Last is { } memory ? $"\nHost memory: {HostMemoryWatch.Line}{(HostMemoryWatch.Level(memory) switch { 2 => "   ·   FULL: save and restart", 1 => "   ·   filling up: restart soon", _ => "" })}" : "");
            if (!_full) return;
            _text.Clear();
            if (_page == "Actors")
                foreach (var a in s.Actors)
                {
                    var p = GameStateView.FieldPoint(a.Position);
                    _text.AppendLine($"#{a.Slot,-4} {a.Model,-8}  {p:F1}  motion {a.Motion:x8} @ {a.MotionFrame:F1}" +
                                     (GameStateView.Drawn(a) ? "" : "  [not drawn]"));
                }
            else if (_page == "Snapshot")
            {
                _lines = 0;
                Dump(typeof(Api.Snapshot).GetField(_section)?.GetValue(s), 0, _pick);
                if (_lines >= _maxLines) _text.AppendLine($"… cut at {_maxLines} lines: pick one record by its index above.");
            }
            // Text layout is the expensive part: only hand the label a page that changed.
            string page = _text.ToString();
            if (page != _shown) _body!.text = _shown = page;
        }

        /// <summary>For the self-check: the full panel on the Snapshot page at <paramref name="section"/>.</summary>
        internal void ShowSnapshot(string section)
        {
            if (GameHost.Instance is not { } host) return;
            _page = "Snapshot"; _section = section; _pick = -1;
            SetMode(host, false, true);
        }

        internal int ShownLength => _shown.Length;

        /// <summary>Lane B26: the compact state view (Shift+F12) is up, for the operations menu's toggle.</summary>
        internal bool CompactShown => _compact;
        /// <summary>Lane B26: shows or hides the compact state view, as Shift+F12 does.</summary>
        internal void ShowCompact(bool on)
        {
            if (GameHost.Instance is { } host && !_automation && on != _compact) SetMode(host, on, false);
        }

        /// <summary>Lane B101: shows or hides the full developer panel (F12), for self-checks.</summary>
        internal void ShowFull(bool on)
        {
            if (GameHost.Instance is { } host && !_automation && on != _full) SetMode(host, false, on);
        }

        internal float PanelScale => _panel != null ? _panel.scale : 0f;
        internal VisualElement? PanelRoot => _layer != null ? _layer.GetComponent<UIDocument>()?.rootVisualElement : null;
        internal string CurrentPage => _page;

        private void SetMode(GameHost host, bool compact, bool full)
        {
            _compact = compact; _full = full; FullOpen = full && enabled;
            // Release the pause if this panel took it (its own hold: other owners keep theirs).
            if (!full) ResumeNative();
            host.Capture(this, full);
            if (_layer == null && (compact || full)) CreatePanel();
            if (_layer == null) return;
            if (!compact && !full && _layer.GetComponent<UIDocument>()?.rootVisualElement?.panel?.focusController?.focusedElement is VisualElement focused)
                focused.Blur();
            _layer.SetActive(compact || full);
            if (compact || full) CreateContent(_layer.GetComponent<UIDocument>().rootVisualElement);
            _next = 0;
        }

        private void CreatePanel()
        {
            _panel = ScriptableObject.CreateInstance<PanelSettings>();
            DevPanelScale.Apply(_panel, Screen.width, Screen.height);
            _panel.sortingOrder = FFXU.Runtime.UI.PanelSortOrder.DevOverlay;
            _panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("StateOverlayTheme");
            _layer = new GameObject("Developer panel");
            _layer.SetActive(false);
            _layer.transform.SetParent(transform, false);
            var doc = _layer.AddComponent<UIDocument>();
            doc.panelSettings = _panel;
            FfxuKeys.WatchTextFocus(doc);
        }

        private void CreateContent(VisualElement root)
        {
            root.pickingMode = PickingMode.Ignore;
            if (Resources.Load<StyleSheet>("ffxu") is { } theme && !root.styleSheets.Contains(theme))
                root.styleSheets.Add(theme);
            var safe = UI.SafeArea.Create(root); // lane B11
            safe.Clear();
            var card = new VisualElement { pickingMode = _full ? PickingMode.Position : PickingMode.Ignore };
            var style = card.style;
            style.position = Position.Absolute; style.right = 12; style.top = 12;
            if (_full) { style.width = 530; style.maxWidth = Length.Percent(92); style.bottom = 12; }
            style.paddingLeft = style.paddingRight = 12; style.paddingTop = style.paddingBottom = 8;
            style.backgroundColor = (Color)new Color32(25, 25, 25, 246);
            style.color = (Color)new Color32(233, 239, 244, 255);
            safe.Add(card);
            var title = new Label(_full ? "DEVELOPER TOOLS  /  F12" : "STATE  /  SHIFT+F12") { pickingMode = PickingMode.Ignore };
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            var header = new VisualElement { pickingMode = PickingMode.Ignore };
            header.style.flexDirection = FlexDirection.Row;
            title.style.flexGrow = 1;
            header.Add(title);
            if (_full) header.Add(new Button(() =>
            {
                if (GameHost.Instance is { } host) SetMode(host, true, false);
            }) { text = "Collapse" });
            card.Add(header);
            _summary = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            card.Add(_summary);
            if (!_full) return;
            _status = new Label { enableRichText = false };
            _status.style.whiteSpace = WhiteSpace.Normal;
            var actions = new VisualElement(); card.Add(actions);
            var devsave = new IntegerField("Developer save") { value = 7 };
            var battle = new TextField("Battle (field,group,formation)") { value = "3,0,0" };
            // lane B148: from anywhere: a battle is left first, under the loading cover (SaveController.LoadDevSave)
            AttachAction(actions, devsave, "Load", () =>
            {
                if (GameHost.Instance?.Game is not { } g || UI.Ui.Instance is not { } ui) return;
                if (!g.IsRunning) { SetStatus(UI.GameStoppedRules.StoppedLabel + "."); return; }
                int before = ui.SaveNoticeSeq;
                if (ui.LoadDevSave(g, devsave.value)) DevSaveAsked(g);
                else SetStatus(ui.SaveNoticeSeq != before ? ui.SaveNotice : "Another save or load is running.");
            });
            AttachAction(actions, battle, "Start", () =>
            {
                if (GameHost.Instance?.Game is { IsRunning: false }) { SetStatus(UI.GameStoppedRules.StoppedLabel + "."); return; }
                var parts = battle.value.Split(',');
                if (parts.Length == 3 && int.TryParse(parts[0], out int field) && int.TryParse(parts[1], out int group)
                    && int.TryParse(parts[2], out int form)) Request(g => g.RequestBattle(field, group, form), battle: true);
                else _status!.text = "Enter three integers: field, group, formation.";
            });
            if (BuildFlavor.IsDev)
            {
                var winRow = new VisualElement(); winRow.style.flexDirection = FlexDirection.Row;
                winRow.Add(new Button(() => Request(WinRequest, battle: true, win: true)) { text = "Win this battle" });
                actions.Add(winRow);
            }
            var speed = new FloatField("Core speed (0.25–16×)") { value = (float)(GameHost.Instance?.Game?.Speed ?? 1) };
            AttachAction(actions, speed, "Apply", () =>
            {
                if (GameHost.Instance?.Game is { } game) speed.value = (float)game.SetSpeed(speed.value);
                // lane B215: a running cutscene skip leaves a speed typed here
                FFXU.Runtime.UI.Ui.Instance?.Pause?.NoteHandPickedSpeed();
            });
            var hold = new Button { text = _held ? "Resume updates" : "Pause updates" };
            hold.clicked += () =>
            {
                if (GameHost.Instance is not { Game: { } game } host) return;
                if (_held) ResumeNative();
                else
                {
                    host.HoldPause(PauseOwner, true, out bool refused);
                    if (refused) { SetStatus(game.LastError); return; }
                    _held = true;
                }
                hold.text = _held ? "Resume updates" : "Pause updates";
            };
            var time = new VisualElement(); time.style.flexDirection = FlexDirection.Row;
            time.Add(hold);
            time.Add(new Button(() =>
            {
                if (!_held || GameHost.Instance?.Game is not { } game) return;
                if (!game.Step()) SetStatus(game.LastError);
            }) { text = "Step one update" });
            card.Add(time);
            card.Add(new Label("Real time runs while paused."));
            // Saves (the owner, 2026-12-04): a numbered save in the active book now, and a standing option that copies
            // each new autosave (ffx_000) to the next free slot of its book.
            var saves = new VisualElement(); saves.style.flexDirection = FlexDirection.Row; saves.style.alignItems = Align.Center;
            saves.Add(new Button(() =>
            {
                if (GameHost.Instance?.Game is not { } game || UI.Ui.Instance is not { } ui) return;
                // The save is packed at a native frame boundary: parked updates would never reach one.
                if (_held) { ResumeNative(); SetMode(GameHost.Instance!, false, true); }
                _saveNoticeSeq = ui.SaveNoticeSeq;
                SetStatus(ui.SaveNow(game));
            }) { text = "Save now" });
            var keep = new Toggle("Copy every new autosave to a new slot") { value = UI.Ui.Instance?.Autosaves.Enabled == true };
            keep.RegisterValueChangedCallback(e =>
            {
                if (UI.Ui.Instance is not { } ui) { keep.SetValueWithoutNotify(false); return; }
                ui.Autosaves.Enabled = e.newValue;
                SetStatus(e.newValue ? "New autosaves will be copied to a new slot." : "Autosaves are no longer copied.");
            });
            keep.style.marginLeft = 12;
            saves.Add(keep);
            card.Add(saves);
            // lane B88: hide the room's sky (domes and cloud layers), live, to see water and falls in front of it
            var sky = new Toggle("Hide the sky (flat grey behind the room; --no-sky)") { value = SkyToggle.Hidden };
            sky.RegisterValueChangedCallback(e =>
            {
                SkyToggle.Hidden = e.newValue;
                SetStatus(e.newValue ? "The sky is hidden: the room clears to flat grey." : "The sky is drawn again.");
            });
            card.Add(sky);
            _status.text = _response;
            card.Add(_status);
            var pages = new VisualElement(); pages.style.flexDirection = FlexDirection.Row;
            foreach (string page in new[] { "Actors", "Snapshot" })
                pages.Add(new Button(() =>
                {
                    _page = page; _next = 0;
                    _snapshotField!.style.display = page == "Snapshot" ? DisplayStyle.Flex : DisplayStyle.None;
                    _pickField!.style.display = page == "Snapshot" ? DisplayStyle.Flex : DisplayStyle.None;
                }) { text = page });
            card.Add(pages);
            var sections = new List<string>();
            foreach (var field in typeof(Api.Snapshot).GetFields(BindingFlags.Public | BindingFlags.Instance)) sections.Add(field.Name);
            _snapshotField = new DropdownField("Snapshot section", sections, _section);
            _snapshotField.style.display = _page == "Snapshot" ? DisplayStyle.Flex : DisplayStyle.None;
            _snapshotField.RegisterValueChangedCallback(e => { _section = e.newValue; _pick = -1; _pickField?.SetValueWithoutNotify(-1); _next = 0; });
            card.Add(_snapshotField);
            // A list section (Actors, ...) shows a few records; an index shows that one record in full (-1: the overview).
            _pickField = new IntegerField("Record index (-1 overview)") { value = _pick };
            _pickField.style.display = _page == "Snapshot" ? DisplayStyle.Flex : DisplayStyle.None;
            _pickField.RegisterValueChangedCallback(e => { _pick = Math.Max(-1, e.newValue); _next = 0; });
            card.Add(_pickField);
            var scroll = new ScrollView(); scroll.style.flexGrow = 1; card.Add(scroll);
            _body = new Label { enableRichText = false }; scroll.Add(_body);
            _shown = "";
            // The default runtime theme draws light controls even inside this dark card.
            card.Query<Button>().ForEach(button => button.style.color = Color.black);
            card.Query<VisualElement>(className: "unity-base-text-field__input")
                .ForEach(input => input.style.color = Color.black);
            card.Query<Toggle>().ForEach(toggle => toggle.labelElement.style.color = (Color)new Color32(233, 239, 244, 255));
            _snapshotField.Query<VisualElement>(className: "unity-base-popup-field__input")
                .ForEach(input => input.style.color = Color.black);
        }

        /// <summary>Lets go of F12's hold; the game runs again unless another owner still holds it (then the status says who).</summary>
        private void ResumeNative()
        {
            if (!_held) return;
            _held = false;
            if (GameHost.Instance is not { } host) return;
            host.HoldPause(PauseOwner, false, out bool refused);
            string others = host.PauseHolds.Others(PauseOwner);
            if (others.Length > 0) SetStatus($"F12 let go, but the game is still held by {others}.");
            else if (refused) SetStatus(host.Game?.LastError ?? "The game did not resume.");
        }

        private static void AttachAction(VisualElement parent, VisualElement field, string text, Action action)
        {
            var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row;
            field.style.flexGrow = 1; row.Add(field);
            row.Add(new Button(action) { text = text }); parent.Add(row);
        }

        /// <summary>The panel's forced win (its "Win this battle" button): named, so the panel knows a "battle win:"
        /// answer from its own request (lane B545).</summary>
        private static bool WinRequest(FfxGame game) => game.RequestBattleWin();

        /// <summary>Lane B148: the developer save waits in the save controller (a battle is left first); its reply comes
        /// through the request results as before, so the panel waits for it as for any request.</summary>
        private void DevSaveAsked(FfxGame game)
        {
            if (_request) return;
            if (_held) { ResumeNative(); SetMode(GameHost.Instance!, false, true); }
            _request = true; _battleAsked = false; _devSaveAsked = true;
            _answers.Clear();
            _winAsked = false;
            _requestUpdate = GameHost.Instance!.View.Current?.Update ?? -1L;
            _requestDeadline = Time.realtimeSinceStartupAsDouble + 45; // a battle left first, then the load
            SetStatus(game.LoadAvailability == 3 ? "Leaving the battle, then loading…" : "Request queued");
        }

        private void Request(Func<FfxGame, bool> send, bool battle = false, bool win = false)
        {
            if (_request || GameHost.Instance?.Game is not { } game) return;
            if (!send(game)) { SetStatus(game.LastError); return; }
            if (_held) { ResumeNative(); SetMode(GameHost.Instance!, false, true); }
            _request = true; _battleAsked = battle; _devSaveAsked = false;
            _answers.Clear();
            _winAsked = win; // lane B545: a "battle win:" answer is then the panel's own, not the --battle-win shortcut's
            _requestUpdate = GameHost.Instance!.View.Current?.Update ?? -1L;
            // the game answers a battle request within 600 of its updates (20 s at full speed)
            _requestDeadline = Time.realtimeSinceStartupAsDouble + (battle ? 30 : 10);
            SetStatus("Request queued");
        }

        /// <summary>
        /// Whether a battle request's answer says the battle runs. The native library prefixes every failure with
        /// "err " ("err no battle after 600 updates", "err a battle is running").
        /// </summary>
        public static bool BattleStarted(string? result) =>
            !string.IsNullOrEmpty(result) && !result!.StartsWith("err", StringComparison.Ordinal);

        /// <summary>
        /// What the panel says when a request got no answer in time: the game's update number when it was asked and
        /// now (-1: no state yet). A game that did not move at all is frozen or held, and the request still waits.
        /// </summary>
        public static string NoResult(long askedAt, long now) =>
            now < 0 || now == askedAt
                ? "The game is not updating, so the request is still waiting. Nothing was started."
                : "No request result before timeout.";

        private void SetStatus(string message)
        {
            _response = message;
            if (_status != null) _status.text = message;
        }

        /// <summary>The public sections of <see cref="Api.Snapshot"/>, cached once for <see cref="DumpAll"/> and
        /// <see cref="DumpSection"/>.</summary>
        internal static readonly FieldInfo[] SnapshotSections =
            typeof(Api.Snapshot).GetFields(BindingFlags.Public | BindingFlags.Instance);

        /// <summary>
        /// Lane B111 (pause-info): the whole snapshot as text for a bug report: every section, dumped as the Snapshot page
        /// dumps it, with every record of a list (the page shows the first three) and up to <paramref name="linesPerSection"/>
        /// lines each.
        /// </summary>
        internal string DumpAll(Api.Snapshot s, int linesPerSection)
        {
            var into = new StringBuilder(64 * 1024);
            foreach (var field in SnapshotSections) DumpSection(into, s, field, linesPerSection);
            return into.ToString();
        }

        /// <summary>Dumps one section of <paramref name="s"/> into <paramref name="into"/> with its own
        /// <paramref name="linesPerSection"/> budget, so a bug report can spread the dump over frames.</summary>
        internal void DumpSection(StringBuilder into, Api.Snapshot s, FieldInfo section, int linesPerSection)
        {
            var text = _text;
            int lines = _lines, max = _maxLines, preview = _preview;
            _text = into; _lines = 0; _maxLines = linesPerSection; _preview = int.MaxValue;
            try
            {
                _text.Append("== ").Append(section.Name).AppendLine(" ==");
                Dump(section.GetValue(s), 0);
                if (_lines >= _maxLines) _text.AppendLine($"… cut at {_maxLines} lines");
            }
            finally { _text = text; _lines = lines; _maxLines = max; _preview = preview; }
        }

        private void Dump(object? value, int depth, int pick = -1)
        {
            if (_lines >= _maxLines) return;
            if (value == null || value is string || value.GetType().Namespace != "FFXU.Api" && value is not IList)
            { Line(value?.ToString() ?? "null"); return; }
            if (value is IList items)
            {
                if (Numbers(items)) return;
                if (depth == 0 && pick >= 0)
                {
                    if (pick >= items.Count) { Line($"{items.Count} records; no record {pick}"); return; }
                    Line($"record {pick} of {items.Count}");
                    Dump(items[pick], depth + 1);
                    return;
                }
                int shown = depth == 0 ? Math.Min(items.Count, _preview) : 0;
                Line(items.Count == 0 ? "(empty)" : shown < items.Count
                    ? $"{items.Count} records" + (shown > 0 ? $" (the first {shown}; pick one by index for the rest)" : "")
                    : $"{items.Count} records");
                for (int i = 0; i < shown && _lines < _maxLines; i++)
                {
                    _text.Append(' ', (depth + 1) * 2).Append('[').Append(i).Append("] ");
                    Dump(items[i], depth + 2);
                }
                return;
            }
            _text.AppendLine(); _lines++;
            var type = value.GetType();
            if (!_fields.TryGetValue(type, out var fields))
                _fields[type] = fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
            foreach (var field in fields)
            {
                if (_lines >= _maxLines) return;
                _text.Append(' ', depth * 2).Append(field.Name).Append(": ");
                Dump(field.GetValue(value), depth + 1);
            }
        }

        private void Line(string text) { _text.AppendLine(text); _lines++; }

        /// <summary>A list of numbers on one line: a 16-float matrix as its translation, others up to
        /// <see cref="MaxNumbers"/> values.</summary>
        private bool Numbers(IList items)
        {
            if (items is float[] m && m.Length == 16)
            {
                _text.Append("matrix, translation (").Append(m[12].ToString("F2")).Append(", ").Append(m[13].ToString("F2"))
                    .Append(", ").Append(m[14].ToString("F2")).AppendLine(")");
                _lines++;
                return true;
            }
            if (items.Count == 0 || items[0] is not (float or double or int or uint or short or ushort or byte or sbyte or long or ulong or bool))
                return false;
            _text.Append('[');
            int n = Math.Min(items.Count, MaxNumbers);
            for (int i = 0; i < n; i++) _text.Append(i == 0 ? "" : ", ").Append(items[i] is float f ? f.ToString("G6") : items[i]);
            _text.AppendLine(items.Count > n ? $", … {items.Count} values]" : "]");
            _lines++;
            return true;
        }

        private void OnDisable()
        {
            GameHost.Instance?.Capture(this, false);
            ResumeNative();
            if (_layer != null) _layer.SetActive(false);
            _compact = _full = false; FullOpen = false;
        }
        private void OnDestroy()
        {
            RequestAnswers.Remove(OnAnswers);
            if (_panel != null) Destroy(_panel);
        }

        /// <summary>
        /// Lane B545: the panel keeps a frame's answers for its next poll. Only while it waits for a request;
        /// otherwise they are not its to show.
        /// </summary>
        private void OnAnswers(string[] answers)
        {
            if (!_request) return;
            foreach (string answer in answers)
            {
                if (_answers.Count >= 64) _answers.RemoveAt(0);
                _answers.Add(answer);
            }
        }

        /// <summary>Every ask this panel makes (review B545), so its collector keeps each kind's answers for its
        /// poll and no other's: a battle start (or a win) or a developer save, success and refusals alike.</summary>
        internal static readonly string[] PanelKinds =
        {
            "battle field", "a battle is running", "another battle was asked for", "no battle after",
            "ResetEncountExe:", "the run ended", "developer save", "battle leave:", "battle leave refused:",
        };

        /// <summary>
        /// Lane B545, review B545: whether an answer from the shared queue is this panel's response. Answers carry
        /// no request id, so they are known by their kind: the panel owns its own request's success line and its
        /// refusals (whose text after "err " starts with the same reason), and nothing else — a refused win, warp
        /// or save settle no request of another kind's. The forced win here is the panel's own only when it asked
        /// for it itself (<paramref name="winAsked"/>), besides the battle it asked to start; a developer save is
        /// preceded by the battle leave that clears the way, which the poll reports without settling.
        /// </summary>
        internal static bool OwnAnswer(string answer, bool winAsked, bool devSaveAsked = false, bool battleAsked = false)
        {
            var kinds = winAsked ? WinAndBattleKinds
                : devSaveAsked ? DevSaveKinds
                : battleAsked ? BattleKinds : PanelKinds;
            return RequestAnswers.ForKind(new[] { answer }, kinds).Length > 0;
        }

        /// <summary>A developer save's answers, the battle leave ahead of it included.</summary>
        internal static readonly string[] DevSaveKinds = { "developer save", "battle leave:", "battle leave refused:" };

        /// <summary>A battle start's answers (the panel's or a self-test's kind).</summary>
        internal static readonly string[] BattleKinds =
        {
            "battle field", "a battle is running", "another battle was asked for", "no battle after",
            "ResetEncountExe:", "the run ended",
        };

        /// <summary>The panel's win button asked for a battle and a win: both kinds are its own.</summary>
        internal static readonly string[] WinAndBattleKinds =
        {
            "battle win:", "battle win refused:", "battle field", "a battle is running",
            "another battle was asked for", "no battle after", "ResetEncountExe:", "the run ended",
        };
    }
}
