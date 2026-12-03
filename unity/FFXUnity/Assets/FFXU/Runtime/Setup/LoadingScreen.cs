#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.Setup
{
    /// <summary>
    /// Hosts <see cref="LoadingView"/> on a panel of its own above the game's UI, for every run with a game: while the
    /// shown area is not the game's current one (the next map imports), the view lists the files and turns a showcase.
    /// Automated runs (self-tests, the sweep's and bench's pictures) never show it, unless <c>--loading-shots</c> asks.
    /// </summary>
    [DefaultExecutionOrder(210)]
    public sealed class LoadingScreen : MonoBehaviour
    {
        internal static LoadingScreen? Instance { get; private set; }
        private LoadingView? _view;
        private PanelSettings? _settings;
        private readonly List<Actor> _actors = new();
        private bool _automated;
        private Snapshot? _snapshot;
        // Made once: Tick runs every frame and must not allocate.
        private Func<IReadOnlyList<Actor>>? _actorsOf;
        private Func<int, string>? _weaponOf;
        /// <summary>True while the screen is up (or fading); the self-test and the timing read it.</summary>
        internal bool Shown { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var host = GameHost.Instance;
            if (host != null && !GameSettings.Flag("no-game")) host.gameObject.AddComponent<LoadingScreen>();
        }

        private void Awake()
        {
            Instance = this;
            _automated = FpsHud.IsAutomated(Environment.GetCommandLineArgs()) && !GameSettings.Flag("loading-shots")
                && GameSettings.Arg("loading-shots") == null && !GameSettings.Flag("selftest-firstrun") && GameSettings.Arg("selftest-firstrun") == null;
            if (GameSettings.Flag("no-loading-screen")) _automated = true;
        }

        private void Build()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = new Vector2Int(1280, 720);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.sortingOrder = 70; // above the game's UI, below the welcome (80)
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            var root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute; root.style.left = 0; root.style.top = 0; root.style.right = 0; root.style.bottom = 0;
            if (Resources.Load<StyleSheet>("ffxu-setup") is { } sheet) root.styleSheets.Add(sheet);
            if (Resources.Load<Font>("Lato-Regular") is { } font) root.style.unityFont = font;
            _view = new LoadingView(root);
        }

        private void LateUpdate()
        {
            if (_automated || GameHost.Instance is not { Started: true } host) return;
            var snapshot = host.View.Current;
            var world = StateView3D.Instance;
            bool waiting = snapshot != null && world != null && SetupFlow.Instance is not { Covering: true }
                && MapPrefetch.IsMapLevel(snapshot.World.Level) && world.MapLevel != snapshot.World.Level;
            if (_view == null) { if (!waiting) return; Build(); }
            _snapshot = snapshot;
            _actorsOf ??= Actors;
            _weaponOf ??= Weapon;
            _view!.Tick(waiting, Time.realtimeSinceStartupAsDouble, _actorsOf, _weaponOf, world?.Library);
            Shown = _view.Visible;
        }

        private IReadOnlyList<Actor> Actors()
        {
            _actors.Clear();
            if (_snapshot != null) _actors.AddRange(_snapshot.Actors);
            return _actors;
        }

        // The member's weapon in the game's text: asked once per showcase, never per frame.
        private static string Weapon(int member)
        {
            var host = GameHost.Instance;
            if (host?.Game is not { } game || host.View.Current is not { } s || member < 0 || member >= s.Save.Members.Count) return "";
            var gear = s.Save.Members[member].WeaponGear;
            return gear.Used ? MessageView.Clean(game.WeaponName(Interop.FfxGame.GearRecord(gear), MessageView.LanguageCode(s.World.Language))) : "";
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _view?.Dispose();
            if (_settings != null) Destroy(_settings);
        }
    }
}
