using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.TextCore.Text;
using UnityEngine.TextCore.LowLevel;

namespace FFXU.Runtime.UI
{
    [DefaultExecutionOrder(100)]
    internal sealed class Ui : MonoBehaviour
    {
        internal static Ui Instance { get; private set; }
        internal MessageView Messages { get; private set; }
        internal BattleMenuView Battle { get; private set; }
        internal FlashScreens Flash { get; private set; }
        internal PauseView Pause { get; private set; }
        internal FieldMenuView Field => _field;
        internal int DamageNumbers => _hud.VisibleNumbers;
        private PanelSettings _settings;
        private FontAsset _textFont;
        private bool _cjkLoaded;
        private readonly List<FontAsset> _fontFallbacks = new();
        private BattleHudView _hud;
        private FieldMenuView _field;
        private SaveLoadView _saves;
        private OpeningView _opening;
        private BoosterView _boosters;
        private long _decoded = -1;
        private bool _reportedFailure;
        private readonly List<MenuList> _menus = new();
        private readonly UiText _text = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterOpening() => GameHost.WantNativeOpening = () => !OptionsPanel.SkipIntro;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallAtSceneLoad()
        {
            if (!GameHost.UsesSetup && !GameSettings.Flag("boot-first-frame")) { Install(); Instance?.LoadCjkFonts("jp"); }
        }

        // Called after the first setup frame; safe to call again on the fast acceptance path.
        internal static void BuildDeferred(string language = null)
        {
            Install();
            Instance?.LoadCjkFonts(language);
        }

        internal static void Install()
        {
            if (GameHost.Instance == null || Instance != null) return;
            var layer = new GameObject("FFXU game UI");
            layer.transform.SetParent(GameHost.Instance.transform, false);
            layer.AddComponent<Ui>();
            layer.AddComponent<UiSelfTest>();
        }

        private void Awake()
        {
            Instance = this;
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = new Vector2Int(1280, 720);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = 10;
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            var root = doc.rootVisualElement;
            root.style.flexGrow = 1;
            root.pickingMode = PickingMode.Ignore;
            root.AddToClassList("ui-game");
            var theme = Resources.Load<StyleSheet>("ffxu");
            if (theme != null) root.styleSheets.Add(theme);
            InstallFonts(root);
            Flash = new FlashScreens();
            _hud = new BattleHudView(root);
            _field = new FieldMenuView(root, this);
            Battle = new BattleMenuView(root, this);
            _saves = new SaveLoadView(root, this);
            Messages = new MessageView(root, this);
            _boosters = new BoosterView(root);
            _opening = new OpeningView(root);
            Pause = new PauseView(root, this);
        }

        private void InstallFonts(VisualElement root)
        {
            var font = Resources.Load<Font>("Lato-Regular");
            if (font == null) return;
            _textFont = FontAsset.CreateFontAsset(font);
            if (_textFont == null) return;
            root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_textFont));
        }

        private void LoadCjkFonts(string language)
        {
            if (_cjkLoaded || _textFont == null || language is not ("jp" or "kr" or "ch")) return;
            _cjkLoaded = true;
            string[] families = { "Noto Sans CJK JP", "Yu Gothic", "Meiryo", "Noto Sans CJK KR", "Malgun Gothic", "Noto Sans CJK SC", "Microsoft YaHei" };
            var installed = new HashSet<string>(Font.GetOSInstalledFontNames(), StringComparer.OrdinalIgnoreCase);
            foreach (string family in families)
            {
                if (!installed.Contains(family)) continue;
                var fallback = FontAsset.CreateFontAsset(family, "Regular", 60, 6, GlyphRenderMode.SDFAA);
                if (fallback != null) _fontFallbacks.Add(fallback);
            }
            _textFont.fallbackFontAssetTable = _fontFallbacks;
        }

        internal MenuList Menu(VisualElement parent, string name, bool horizontal = false)
        {
            var list = new MenuList(parent, name, horizontal);
            _menus.Add(list);
            return list;
        }

        private void LateUpdate()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.Error.Length != 0) return;
            try
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!Pause.Blocking)
                {
                    Flash.Poll(game, now);
                    _opening.Tick(host, game, Flash, now);
                }
                Pause.WarmUp(_textFont); // once, the first frame the game runs (Ui built at scene load or deferred)
                if (host.StartupPackPending || host.View.Current is not { } s) return;
                LoadCjkFonts(MessageView.LanguageCode(s.World.Language));
                _text.Bind(game, s.World.Language);
                if (_decoded != host.View.Decoded)
                {
                    _decoded = host.View.Decoded;
                    _hud.Render(s, _text);
                    _field.Render(s, _text);
                    Battle.Render(s, _text);
                    Messages.Render(s, _text);
                }
                if (!Pause.Blocking)
                {
                    _hud.Place();
                    Battle.Place();
                    _saves.Render(s, Flash);
                    _boosters.Render(s, Flash, now);
                }
                Pause.Tick(host, game, s, _text);
                for (int i = 0; i < _menus.Count; i++)
                    _menus[i].Pump(host, now, Pause.Blocking);
            }
            catch (Exception e)
            {
                if (_reportedFailure) return;
                _reportedFailure = true;
                Debug.LogException(e);
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Pause?.Dispose();
            if (_settings != null) Destroy(_settings);
            foreach (var font in _fontFallbacks) Destroy(font);
            if (_textFont != null) Destroy(_textFont);
        }

        internal static VisualElement Panel(VisualElement parent, string name, float width = 0)
        {
            var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            e.AddToClassList("ui-panel");
            if (width > 0) e.style.width = width;
            parent.Add(e);
            return e;
        }

        internal static Label Label(VisualElement parent, string style = "ui-copy", string text = "")
        {
            var e = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            e.AddToClassList(style);
            parent.Add(e);
            return e;
        }

        internal static void Show(VisualElement e, bool show)
        {
            var display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display.value != display) e.style.display = display;
        }

        internal static void Center(VisualElement box)
        {
            box.style.alignSelf = Align.Center;
            box.style.top = Length.Percent(12);
        }

        internal static void Text(Label label, string text)
        {
            if (label.text != text) label.text = text;
        }

        internal void SetScale(float scale) { if (_settings != null) _settings.scale = scale; }

        internal static UnityEngine.Camera Camera => StateView3D.ClassicCamera;
    }

    internal sealed class UiText
    {
        internal FfxGame Game { get; private set; }
        internal string Language { get; private set; }
        private readonly Dictionary<string, string> _raw = new(), _decoded = new();
        private readonly Dictionary<(int, bool), string> _loc = new();
        private readonly Dictionary<int, string> _kernel = new(), _grid = new();
        private readonly Dictionary<long, string> _gear = new();

        internal void Bind(FfxGame game, byte language)
        {
            var code = MessageView.LanguageCode(language);
            if (ReferenceEquals(Game, game) && Language == code) return;
            Game = game; Language = code;
            _raw.Clear(); _decoded.Clear(); _kernel.Clear(); _loc.Clear(); _grid.Clear(); _gear.Clear();
        }

        internal string Raw(byte[] bytes) => Cached(bytes, _raw, true);
        internal string Decoded(byte[] bytes) => Cached(bytes, _decoded, false);

        private string Cached(byte[] bytes, Dictionary<string, string> cache, bool plain)
        {
            if (bytes.Length == 0) return "";
            string key = Convert.ToBase64String(bytes);
            if (cache.TryGetValue(key, out var value)) return value;
            if (cache.Count >= 512) cache.Clear();
            value = Game.DecodeText(bytes, Language);
            return cache[key] = plain ? MessageView.Clean(value) : value;
        }

        internal string Kernel(int id)
        {
            if (!_kernel.TryGetValue(id, out var value)) _kernel[id] = value = MessageView.Clean(Game.KernelName(id, Language));
            return value.Length == 0 ? $"0x{id:x4}" : value;
        }

        internal string Message(Snapshot snapshot, Message message)
        {
            var result = Game.MessageText(snapshot.Update, message.Window, Language);
            return result.Length > 0 ? result : Decoded(message.Text);
        }

        internal string BattleHelp(Snapshot snapshot) =>
            MessageView.Clean(Game.MessageText(snapshot.Update, uint.MaxValue, Language));

        // All current non-Tk kit calls belong to the old Flash Esc pages. Keep
        // their encoding explicit and do not interpret literal UTF-8 as TO markup.
        internal string Loc(int id, string fallback) => Loc(id, fallback, true);
        internal string TkLoc(int id, string fallback) => Loc(id, fallback, false);

        private string Loc(int id, string fallback, bool flash)
        {
            if (id < 0) return fallback;
            var key = (id, flash);
            if (!_loc.TryGetValue(key, out var value))
            {
                value = Game.LocalizedText((uint)id, Language, flash);
                _loc[key] = value = flash ? value.Replace("@el@", "\n").Trim() : MessageView.Clean(value);
            }
            return value.Length == 0 ? fallback : value;
        }

        internal string Grid(int id)
        {
            if (!_grid.TryGetValue(id, out var value)) _grid[id] = value = MessageView.Clean(Game.GridNodeName(id, Language));
            return value;
        }

        internal string Gear(GearSpoil item)
        {
            long key = FfxGame.GearRecord(item);
            if (!_gear.TryGetValue(key, out var value)) _gear[key] = value = MessageView.Clean(Game.WeaponName(key, Language));
            return value;
        }

        internal string Member(Snapshot s, int index)
        {
            var named = index >= 0 && index < s.Save.Members.Count ? Raw(s.Save.Members[index].Name) : "";
            return named.Length == 0 ? $"#{index}" : named;
        }
    }
}
