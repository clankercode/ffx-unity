using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace FFXU.Runtime.UI
{
    public sealed class OptionsPanel
    {
        private static readonly int Glow = Shader.PropertyToID("_ffx_glow");
        private static readonly FullScreenMode[] Modes = { FullScreenMode.FullScreenWindow, FullScreenMode.Windowed, FullScreenMode.ExclusiveFullScreen };
        private static readonly string[] ModeNames = { "Borderless", "Windowed", "Fullscreen" };
        private static readonly string[] Filters = { "FSR 1", "STP", "Off" };
        private static readonly string[] Aa = { "Off", "FXAA", "SMAA", "TAA" };
        private static readonly double[] Speeds = { 0.25, 0.5, 1, 2, 4, 8 };
        internal static readonly string[] Categories = { "Display", "Graphics", "Audio", "Game", "Controls", "Interface" };
        private readonly ScrollView[] _pages = new ScrollView[Categories.Length];
        private readonly List<Row>[] _rows = new List<Row>[Categories.Length];
        private readonly List<DisplayInfo> _monitors = new();
        private readonly List<Vector2Int> _resolutions = new();
        private readonly UserSettings _prefs = UserSettings.Current;
        private readonly Ui _ui;
        private FfxGame _game;
        private int _page, _row;
        private bool _inRows;
        private Row _binding;
        private double _lastPointer;
        private static float _renderScale, _brightness = 1;
        private static int _aa;
        private static int _upscaler;
        private static Camera _camera;
        private static bool _applied;
        internal bool Preview => _page < 2;
        internal int Category => _page;
        internal bool Editing => _binding != null;
        internal static bool SkipIntro => UserSettings.Effective().SkipIntro;
        internal static float Brightness => _brightness;
        private sealed class Row
        {
            internal Button Button;
            internal VisualElement Element;
            internal Func<string> Read;
            internal Action<int> Change;
            internal string Name;
            internal int Source;
            internal bool Pad;
        }

        internal OptionsPanel(VisualElement parent, Ui ui)
        {
            _ui = ui;
            Screen.GetDisplayLayout(_monitors);
            foreach (var r in Screen.resolutions)
            {
                var size = new Vector2Int(r.width, r.height);
                if (!_resolutions.Contains(size)) _resolutions.Add(size);
            }
            if (_resolutions.Count == 0) _resolutions.Add(new Vector2Int(Screen.width, Screen.height));
            for (int i = 0; i < _pages.Length; i++)
            {
                var scroll = new ScrollView();
                scroll.AddToClassList("pc-settings-scroll");
                _pages[i] = scroll; _rows[i] = new List<Row>();
                parent.Add(scroll); Ui.Show(scroll, false);
            }
            Choice(0, "Resolution", () => _prefs.Width == 0 ? "Current" : $"{_prefs.Width} × {_prefs.Height}", d =>
            {
                int index = _resolutions.IndexOf(new Vector2Int(_prefs.Width, _prefs.Height));
                var size = _resolutions[Cycle(index, d, _resolutions.Count)]; _prefs.Width = size.x; _prefs.Height = size.y;
                ApplyWindow(_prefs);
            });
            Choice(0, "Window mode", () => _prefs.WindowMode < 0 ? Screen.fullScreenMode.ToString() : ModeNames[_prefs.WindowMode], d =>
            { _prefs.WindowMode = Cycle(_prefs.WindowMode, d, Modes.Length); ApplyWindow(_prefs); });
            Choice(0, "Monitor", () => _prefs.Monitor >= 0 && _prefs.Monitor < _monitors.Count ? _monitors[_prefs.Monitor].name : "Current", d =>
            { if (_monitors.Count == 0) return; _prefs.Monitor = Cycle(_prefs.Monitor, d, _monitors.Count); MoveWindow(_prefs.Monitor); });
            Choice(0, "VSync", () => OnOff(_prefs.VSync), _ => { _prefs.VSync = !_prefs.VSync; ApplyFrameLimit(UserSettings.Effective()); });
            Choice(0, "Frame limit", () => _prefs.FrameLimit < 0 ? "Unlimited" : $"{_prefs.FrameLimit} fps", d =>
            { var caps = UserSettings.FrameLimits; _prefs.FrameLimit = caps[Cycle(Array.IndexOf(caps, _prefs.FrameLimit), d, caps.Length)]; ApplyFrameLimit(UserSettings.Effective()); });
            Slider(1, "Render scale", 0.5f, 1, () => _prefs.RenderScale, v => { _prefs.RenderScale = v; ApplyGraphics(UserSettings.Effective()); });
            Choice(1, "Upscaling", () => Filters[_prefs.Upscaler], d => { _prefs.Upscaler = Cycle(_prefs.Upscaler, d, Filters.Length); ApplyGraphics(UserSettings.Effective()); });
            Choice(1, "Anti-aliasing", () => Aa[_prefs.AntiAliasing], d => { _prefs.AntiAliasing = Cycle(_prefs.AntiAliasing, d, Aa.Length); ApplyGraphics(UserSettings.Effective()); });
            Choice(1, "Glow", () => OnOff(_prefs.Glow), _ => _prefs.Glow = !_prefs.Glow);
            Slider(1, "Brightness", 0.5f, 1.5f, () => _prefs.Brightness, v => { _prefs.Brightness = v; _brightness = v; });
            Slider(2, "Master", 0, 1, () => _prefs.Master, v => { _prefs.Master = v; ApplyAudio(UserSettings.Effective()); });
            Ui.Label(_pages[2], "ui-copy", "Separate music, effects and voice levels need the per-channel audio mixer.");
            Choice(3, "Game speed", () => $"×{_prefs.Speed:0.##}", d => { _prefs.Speed = Speeds[Cycle(Array.IndexOf(Speeds, _prefs.Speed), d, Speeds.Length)]; _game?.SetSpeed(UserSettings.Effective().Speed); });
            Choice(3, "Skip intro · next launch", () => OnOff(_prefs.SkipIntro), _ => _prefs.SkipIntro = !_prefs.SkipIntro);
            Choice(3, "Text language · restart", () => _prefs.TextLanguage.Length == 0 ? "Game default" : _prefs.TextLanguage.ToUpperInvariant(), d =>
            {
                var codes = GameSettings.GameLanguages;
                int next = Cycle(Array.IndexOf(codes, _prefs.TextLanguage) + 1, d, codes.Length + 1);
                _prefs.TextLanguage = next == 0 ? "" : codes[next - 1];
            });
            Ui.Label(_pages[3], "ui-copy", "Voice follows the game language. Story dialogue keeps its in-game settings.");
            var keys = new[] { (0xc8, "Up"), (0xd0, "Down"), (0xcb, "Left"), (0xcd, "Right"), (0x2e, "Confirm"), (0x2d, "Cancel"), (0x2f, "Field menu"), (0x30, "Start"), (0xc9, "L2"), (0xd1, "R2") };
            foreach (var (scan, name) in keys) Binding(scan, false, "Keyboard: " + name);
            var pad = new[] { (1, "Up"), (2, "Down"), (4, "Left"), (8, "Right"), (0x10, "Start"), (0x100, "L1"), (0x200, "R1"), (0x1000, "South"), (0x2000, "East"), (0x4000, "West"), (0x8000, "North") };
            foreach (var (bit, name) in pad) Binding(bit, true, "Pad: " + name);
            Choice(4, "Reset bindings", () => "Restore defaults", _ => { _prefs.Keys = Array.Empty<int>(); _prefs.PadButtons = Array.Empty<int>(); });
            Slider(5, "Interface scale", 0.8f, 1.3f, () => _prefs.UiScale, v => { _prefs.UiScale = v; _ui.SetScale(v); });
            Choice(5, "Auto-hide cursor", () => OnOff(_prefs.AutoHideCursor), _ => { _prefs.AutoHideCursor = !_prefs.AutoHideCursor; Cursor.visible = true; });
            _ui.SetScale(_prefs.UiScale);
            Refresh();
        }

        private void Choice(int page, string name, Func<string> read, Action<int> change)
        {
            var row = new Row { Name = name, Read = read, Change = change };
            var button = new Button(() => { FocusRow(page, row); Change(row, 1); });
            row.Element = row.Button = button;
            button.AddToClassList("pc-setting");
            _rows[page].Add(row); _pages[page].Add(button);
        }

        private void Slider(int page, string name, float low, float high, Func<float> read, Action<float> update)
        {
            var slider = new Slider(name, low, high) { showInputField = true };
            slider.SetValueWithoutNotify(read()); slider.AddToClassList("pc-setting");
            var row = new Row { Element = slider, Name = name, Change = d => slider.value = Mathf.Clamp(slider.value + d * 0.05f, low, high) };
            slider.RegisterValueChangedCallback(e => { FocusRow(page, row); update(e.newValue); Persist(); });
            _rows[page].Add(row); _pages[page].Add(slider);
        }

        private void Binding(int source, bool pad, string title)
        {
            var row = new Row { Name = title, Source = source, Pad = pad };
            row.Read = () => _binding == row ? "Press a control…" : GameInput.BindingName(source, pad);
            row.Change = _ => _binding = row;
            row.Element = row.Button = new Button(() => { FocusRow(4, row); Change(row, 1); });
            row.Element.AddToClassList("pc-setting");
            _rows[4].Add(row); _pages[4].Add(row.Element);
        }

        internal bool CaptureBinding(bool cancel, int scan, int pad)
        {
            if (_binding == null) return false;
            if (cancel) _binding = null;
            else if ((_binding.Pad ? pad : scan) is int control && control > 0)
            {
                GameInput.Bind(_binding.Source, control, _binding.Pad);
                _binding = null; Persist();
            }
            else return true;
            Refresh(); return true;
        }

        private void FocusRow(int page, Row row) { _page = page; _row = _rows[page].IndexOf(row); _inRows = true; }
        private void Change(Row row, int step) { row.Change(step); if (_binding == null) Persist(); Refresh(); }
        internal void Show(FfxGame game) { _game = game; SetCategory(0); }
        internal void Hide() { Ui.Show(_pages[_page], false); _binding = null; }
        internal void SetCategory(int page)
        {
            Ui.Show(_pages[_page], false); _page = page; _row = 0; _inRows = false; Ui.Show(_pages[_page], true); Refresh();
        }
        internal void Navigate(bool up, bool down, bool left, bool right, bool confirm)
        {
            if (!_inRows)
            {
                if (up || down) SetCategory(Cycle(_page, up ? -1 : 1, Categories.Length));
                if (right || confirm) _inRows = true;
            }
            else
            {
                if (up || down) _row = Cycle(_row, up ? -1 : 1, _rows[_page].Count);
                if (left || right || confirm) Change(_rows[_page][_row], left ? -1 : 1);
                if (up || down) _pages[_page].ScrollTo(_rows[_page][_row].Element);
            }
            if (up || down || left || right || confirm) Refresh();
        }
        internal bool Back()
        {
            if (!_inRows) return false;
            _inRows = false; Refresh(); return true;
        }
        internal void ChangeForTest() { _row = 0; Change(_rows[_page][_row], 1); }
        private void Refresh()
        {
            foreach (var row in _rows[_page])
            {
                if (row.Button != null) row.Button.text = $"{row.Name}    ‹  {row.Read()}  ›";
                row.Element.EnableInClassList("ui-row-selected", _inRows && _rows[_page][_row] == row);
            }
        }
        private void Persist()
        {
            try { _prefs.Save(Paths.Data); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { Debug.LogWarning($"ffx: could not save settings ({e.GetType().Name})"); }
        }
        private static string OnOff(bool on) => on ? "On" : "Off";
        private static int Cycle(int i, int d, int n) => i < 0 ? d > 0 ? 0 : n - 1 : (i + d + n) % n;

        internal static void ApplyBeforeGame(UserSettings settings)
        {
            ApplyFrameLimit(settings); ApplyWindow(settings); ApplyGraphics(settings); ApplyAudio(settings);
            if (settings.Monitor >= 0) MoveWindow(settings.Monitor);
        }
        private static void ApplyFrameLimit(UserSettings s) { QualitySettings.vSyncCount = s.VSync ? 1 : 0; Application.targetFrameRate = s.FrameLimit; }
        private static void ApplyWindow(UserSettings s)
        {
            var mode = s.WindowMode < 0 ? Screen.fullScreenMode : Modes[s.WindowMode];
            if (mode == FullScreenMode.ExclusiveFullScreen && Application.platform != RuntimePlatform.WindowsPlayer) mode = FullScreenMode.FullScreenWindow;
            if (s.Width > 0 || s.WindowMode >= 0) Screen.SetResolution(s.Width > 0 ? s.Width : Screen.width, s.Height > 0 ? s.Height : Screen.height, mode);
        }
        private static void MoveWindow(int index)
        {
            var displays = new List<DisplayInfo>(); Screen.GetDisplayLayout(displays);
            if (index < displays.Count) Screen.MoveMainWindowTo(displays[index], new Vector2Int(0, 0));
        }
        private static void ApplyGraphics(UserSettings s)
        {
            _renderScale = s.RenderScale; _upscaler = s.Upscaler; _aa = s.AntiAliasing; _brightness = s.Brightness;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.renderScale = _upscaler == 2 ? 1 : _renderScale;
                urp.upscalingFilter = _upscaler == 0 ? UpscalingFilterSelection.FSR : _upscaler == 1 ? UpscalingFilterSelection.STP : UpscalingFilterSelection.Auto;
            }
            _applied = false;
        }
        private static void ApplyAudio(UserSettings s) => AudioListener.volume = s.Master;
        internal void Tick(bool open, double now)
        {
            if (open || !_prefs.AutoHideCursor || UnityEngine.InputSystem.Mouse.current?.delta.ReadValue().sqrMagnitude > 0)
            { _lastPointer = now; Cursor.visible = true; }
            else if (now - _lastPointer >= 2) Cursor.visible = false;
            var camera = Ui.Camera;
            if (camera != null && (!_applied || _camera != camera))
            {
                _camera = camera; _applied = true;
                _camera.GetUniversalAdditionalCameraData().antialiasing = (AntialiasingMode)_aa;
            }
            if (!_prefs.Glow) Shader.SetGlobalVector(Glow, Vector4.zero);
        }
    }
}
