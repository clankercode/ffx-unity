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
        private readonly StringBuilder _text = new();
        private readonly Dictionary<Type, FieldInfo[]> _fields = new();
        private string _page = "Actors", _section = "World", _response = "";
        private bool _compact, _full, _held, _request, _automation;
        private double _next, _requestDeadline;

        private void Awake() => _automation = GameSettings.Arg("bench") != null || GameSettings.Arg("shot") != null;

        private void Update()
        {
            if (_automation) return;
            var host = GameHost.Instance;
            if (host == null || host.Game is not { } game) return;
            var keys = Keyboard.current;
            if (keys?.f12Key.wasPressedThisFrame == true)
            {
                bool shift = keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed;
                SetMode(host, shift && !_compact, !shift && !_full);
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if ((!_compact && !_full && !_request) || now < _next) return;
            _next = now + .25;
            if (_request)
            {
                foreach (var response in game.RequestResults())
                {
                    SetStatus(response);
                    _request = false;
                }
                if (_request && now > _requestDeadline)
                {
                    _request = false;
                    SetStatus("No request result before timeout.");
                }
            }
            if (!_compact && !_full) return;
            if (host.View.Current is not { } s) { _summary!.text = "Waiting for game state"; return; }
            var w = s.World;
            _summary!.text = $"Map {w.Map}  {w.Level}\nEntrance {w.Entrance}   ·   Story {w.Story}   ·   Update {s.Update}\n"
                + $"{(w.Battle ? "Battle" : "Field")}   ·   {(w.PlayerControl ? "Player control" : "Script control")}   ·   {game.Speed:G}×"
                + (_held ? "   ·   Snapshot held" : "") + $"\n{s.Actors.Count} actors   ·   Game time {s.GameTime:F2} s";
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
                Dump(typeof(Api.Snapshot).GetField(_section)?.GetValue(s), 0);
            _body!.text = _text.ToString();
        }

        private void SetMode(GameHost host, bool compact, bool full)
        {
            _compact = compact; _full = full;
            // The hold lives in the full panel: collapsing or closing it must not leave the world view frozen.
            if (!full && _held) { _held = false; GameStateView.Frozen = false; }
            host.Capture(this, full);
            if (_layer == null && (compact || full)) CreatePanel();
            if (_layer == null) return;
            _layer.SetActive(compact || full);
            if (compact || full) CreateContent(_layer.GetComponent<UIDocument>().rootVisualElement);
            _next = 0;
        }

        private void CreatePanel()
        {
            _panel = ScriptableObject.CreateInstance<PanelSettings>();
            _panel.sortingOrder = 42;
            _panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("StateOverlayTheme");
            _layer = new GameObject("Developer panel");
            _layer.SetActive(false);
            _layer.transform.SetParent(transform, false);
            _layer.AddComponent<UIDocument>().panelSettings = _panel;
        }

        private void CreateContent(VisualElement root)
        {
            root.Clear(); root.pickingMode = PickingMode.Ignore;
            var card = new VisualElement { pickingMode = _full ? PickingMode.Position : PickingMode.Ignore };
            var style = card.style;
            style.position = Position.Absolute; style.right = 12; style.top = 12;
            if (_full) { style.width = 530; style.maxWidth = Length.Percent(92); style.bottom = 12; }
            style.paddingLeft = style.paddingRight = 12; style.paddingTop = style.paddingBottom = 8;
            style.backgroundColor = (Color)new Color32(25, 25, 25, 246);
            style.color = (Color)new Color32(233, 239, 244, 255);
            root.Add(card);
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
            AttachAction(actions, devsave, "Load", () => Request(g => g.RequestDevSave(devsave.value)));
            AttachAction(actions, battle, "Start", () =>
            {
                var parts = battle.value.Split(',');
                if (parts.Length == 3 && int.TryParse(parts[0], out int field) && int.TryParse(parts[1], out int group)
                    && int.TryParse(parts[2], out int form)) Request(g => g.RequestBattle(field, group, form));
                else _status!.text = "Enter three integers: field, group, formation.";
            });
            var speed = new FloatField("Core speed (0.25–8×)") { value = (float)(GameHost.Instance?.Game?.Speed ?? 1) };
            AttachAction(actions, speed, "Apply", () =>
            {
                if (GameHost.Instance?.Game is { } game) speed.value = (float)game.SetSpeed(speed.value);
            });
            var hold = new Button { text = _held ? "Resume view" : "Hold snapshot" };
            hold.clicked += () =>
            {
                if (GameHost.Instance is not { } host) return;
                _held = !_held;
                if (_held) host.View.HoldAtCurrent(); else GameStateView.Frozen = false;
                hold.text = _held ? "Resume view" : "Hold snapshot";
            };
            var time = new VisualElement(); time.style.flexDirection = FlexDirection.Row;
            time.Add(hold);
            var next = new Button(NextSnapshot) { text = "Next available snapshot" };
            time.Add(next); card.Add(time);
            card.Add(new Label("Native pause / single-step unavailable: requires core support."));
            card.Add(new Label("View controls only: the native core keeps running."));
            _status.text = _response;
            card.Add(_status);
            var pages = new VisualElement(); pages.style.flexDirection = FlexDirection.Row;
            foreach (string page in new[] { "Actors", "Snapshot" })
                pages.Add(new Button(() =>
                {
                    _page = page; _next = 0;
                    _snapshotField!.style.display = page == "Snapshot" ? DisplayStyle.Flex : DisplayStyle.None;
                }) { text = page });
            card.Add(pages);
            var sections = new List<string>();
            foreach (var field in typeof(Api.Snapshot).GetFields(BindingFlags.Public | BindingFlags.Instance)) sections.Add(field.Name);
            _snapshotField = new DropdownField("Snapshot section", sections, _section);
            _snapshotField.style.display = _page == "Snapshot" ? DisplayStyle.Flex : DisplayStyle.None;
            _snapshotField.RegisterValueChangedCallback(e => { _section = e.newValue; _next = 0; });
            card.Add(_snapshotField);
            var scroll = new ScrollView(); scroll.style.flexGrow = 1; card.Add(scroll);
            _body = new Label { enableRichText = false }; scroll.Add(_body);
            // The default runtime theme draws light controls even inside this dark card.
            card.Query<Button>().ForEach(button => button.style.color = Color.black);
            card.Query<VisualElement>(className: "unity-base-text-field__input")
                .ForEach(input => input.style.color = Color.black);
            _snapshotField.Query<VisualElement>(className: "unity-base-popup-field__input")
                .ForEach(input => input.style.color = Color.black);
        }

        private void NextSnapshot()
        {
            if (!_held || GameHost.Instance is not { Game: { } game } host) return;
            GameStateView.Frozen = false;
            try { host.View.Refresh(game); }
            finally { host.View.HoldAtCurrent(); }
            _next = 0;
        }

        private static void AttachAction(VisualElement parent, VisualElement field, string text, Action action)
        {
            var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row;
            field.style.flexGrow = 1; row.Add(field);
            row.Add(new Button(action) { text = text }); parent.Add(row);
        }

        private void Request(Func<FfxGame, bool> send)
        {
            if (_request || GameHost.Instance?.Game is not { } game) return;
            if (!send(game)) { SetStatus(game.LastError); return; }
            if (_held) { _held = false; GameStateView.Frozen = false; SetMode(GameHost.Instance!, false, true); }
            _request = true;
            _requestDeadline = Time.realtimeSinceStartupAsDouble + 10;
            SetStatus("Request queued");
        }

        private void SetStatus(string message)
        {
            _response = message;
            if (_status != null) _status.text = message;
        }

        private void Dump(object? value, int depth)
        {
            if (value == null || value is string || value.GetType().Namespace != "FFXU.Api" && value is not IList)
            { _text.AppendLine(value?.ToString() ?? "null"); return; }
            _text.AppendLine();
            if (value is IList items)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    _text.Append(' ', depth * 2).Append('[').Append(i).Append("] ");
                    Dump(items[i], depth + 1);
                }
                return;
            }
            var type = value.GetType();
            if (!_fields.TryGetValue(type, out var fields))
                _fields[type] = fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
            foreach (var field in fields)
            {
                _text.Append(' ', depth * 2).Append(field.Name).Append(": ");
                Dump(field.GetValue(value), depth + 1);
            }
        }

        private void OnDisable()
        {
            GameHost.Instance?.Capture(this, false);
            if (_held) { GameStateView.Frozen = false; _held = false; }
            if (_layer != null) _layer.SetActive(false);
            _compact = _full = false;
        }
        private void OnDestroy() { if (_panel != null) Destroy(_panel); }
    }
}
