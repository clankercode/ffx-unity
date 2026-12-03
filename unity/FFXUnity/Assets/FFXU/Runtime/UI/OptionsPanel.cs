using System;
using System.IO;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    public sealed class OptionsPanel
    {
        private static readonly int[] Caps = { 30, 60, 90, 120, 144, 160, 240, -1 };
        private static readonly double[] Speeds = { 0.5, 1, 2, 4 };
        private static readonly int Glow = Shader.PropertyToID("_ffx_glow");
        private static Settings _settings;
        private readonly VisualElement _box;
        private readonly MenuList _list;
        private readonly string[] _rows = new string[5];
        private int _cursor;
        private FfxGame _game;
        private Action _back;
        public static bool SkipIntro => SettingsForUi.SkipIntro;
        internal static bool GlowEnabled => SettingsForUi.Glow;
        private static string SettingsFile => Path.Combine(Paths.Data, "ui-settings.json");

        private static Settings SettingsForUi
        {
            get
            {
                if (_settings != null) return _settings;
                _settings = new Settings { SkipIntro = Debug.isDebugBuild };
                try { if (File.Exists(SettingsFile)) JsonUtility.FromJsonOverwrite(File.ReadAllText(SettingsFile), _settings); }
                catch (Exception e) { Debug.LogWarning($"ffx: could not read UI settings ({e.GetType().Name})"); }
                _settings.Cap = Mathf.Clamp(_settings.Cap, 0, Caps.Length - 1);
                _settings.Speed = Mathf.Clamp(_settings.Speed, 0, Speeds.Length - 1);
                return _settings;
            }
        }

        internal OptionsPanel(VisualElement dim, Ui ui)
        {
            _box = Ui.Panel(dim, "options", 590); Ui.Center(_box);
            Ui.Label(_box, "ui-title", "System setting");
            _list = ui.Menu(_box, "options-rows");
            Ui.Label(_box, "ui-copy", "Use Left or Right to change a setting.");
            Ui.Show(_box, false);
        }

        internal static void ApplyGlow()
        {
            if (!GlowEnabled) Shader.SetGlobalVector(Glow, Vector4.zero);
        }

        internal void Tick(bool open, FfxGame game, Action back, bool up, bool down, bool left, bool right, bool confirm)
        {
            Ui.Show(_box, open);
            if (!open) return;
            _game = game; _back = back;
            if (up) _cursor = (_cursor + _rows.Length - 1) % _rows.Length;
            if (down) _cursor = (_cursor + 1) % _rows.Length;
            if (left || right || confirm) Apply(left ? -1 : 1);
            var settings = SettingsForUi;
            _rows[0] = $"Frame limit    {(Caps[settings.Cap] < 0 ? "Unlimited" : $"{Caps[settings.Cap]} fps")}";
            _rows[1] = $"Glow    {(settings.Glow ? "On" : "Off")}";
            _rows[2] = $"Game speed    ×{Speeds[settings.Speed]:0.0}";
            _rows[3] = $"Skip the intro    {(settings.SkipIntro ? "On" : "Off")}";
            _rows[4] = "Back";
            _list.Present(_rows, _cursor, local: Select);
        }

        private void Select(int row, bool confirm) { _cursor = row; if (confirm) Apply(1); }
        private void Apply(int step)
        {
            var settings = SettingsForUi;
            switch (_cursor)
            {
                case 0:
                    settings.Cap = (settings.Cap + step + Caps.Length) % Caps.Length;
                    ApplyFrameLimit(); break;
                case 1: settings.Glow = !settings.Glow; break;
                case 2:
                    settings.Speed = (settings.Speed + step + Speeds.Length) % Speeds.Length;
                    _game.SetSpeed(Speeds[settings.Speed]); break;
                case 3: settings.SkipIntro = !settings.SkipIntro; break;
                case 4: _back?.Invoke(); return;
            }
            try
            {
                Directory.CreateDirectory(Paths.Data);
                File.WriteAllText(SettingsFile, JsonUtility.ToJson(settings, true));
            }
            catch (Exception e) { Debug.LogWarning($"ffx: could not save UI settings ({e.GetType().Name})"); }
        }

        internal static void ApplyStartup(FfxGame game)
        {
            if (!File.Exists(SettingsFile)) return;
            ApplyFrameLimit();
            if (GameSettings.Arg("speed") == null) game.SetSpeed(Speeds[SettingsForUi.Speed]);
        }

        private static void ApplyFrameLimit()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Caps[SettingsForUi.Cap];
        }

        [Serializable]
        private sealed class Settings
        {
            public int Cap = 1, Speed = 1;
            public bool Glow = true, SkipIntro;
        }
    }
}
