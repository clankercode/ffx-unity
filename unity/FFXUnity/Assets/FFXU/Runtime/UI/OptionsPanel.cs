using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The PC menu's Settings pages. Every row's label is cached and rebuilt only when its value changes, the controls
    /// take no UI Toolkit focus (the menu owns keyboard and pad input), and settings.json is written when a change
    /// settles, not on every slider frame.
    /// </summary>
    public sealed class OptionsPanel
    {
        private static readonly int Glow = Shader.PropertyToID("_ffx_glow");
        private static readonly FullScreenMode[] Modes = { FullScreenMode.FullScreenWindow, FullScreenMode.Windowed, FullScreenMode.ExclusiveFullScreen };
        private static readonly string[] ModeNames = { "Borderless", "Windowed", "Fullscreen" };
        // lane R3: the Developer page is the last category, in dev builds only (DeveloperPage.Available).
        internal static readonly string[] Categories = DeveloperPage.Pages(
            new[] { "Display", "Graphics", "Audio", "Game", "Controls", "Interface", "Mods" }, DeveloperPage.Available);
        /// <summary>The Developer page's index, or -1 in a build without it.</summary>
        internal static readonly int DeveloperPageIndex = DeveloperPage.Available ? Categories.Length - 1 : -1;
        /// <summary>Pages whose settings change the picture: the live scene shows behind them, not the still.</summary>
        private static readonly bool[] LivePreview = { true, true, false, false, false, false };
        internal const int DisplayPage = 0, GraphicsPage = 1, AudioPage = 2, GamePage = 3, ControlsPage = 4, InterfacePage = 5;
        /// <summary>Lane B62: Settings › Mods (the Lua mods), after Interface and before the Developer page.</summary>
        internal const int ModsPageIndex = 6;
        private const string FromCommandLine = "  (command line)";
        private const double SaveDelay = 0.5;
        private readonly ScrollView[] _pages = new ScrollView[Categories.Length];
        private readonly VisualElement _stack;
        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);
        private void ShowPage(int page, bool show) => Move(_pages[page], show);
        /// <summary>On or off screen by translate (PauseView's layers do the same): never display:none.</summary>
        internal static void Move(VisualElement e, bool show)
        {
            var at = show ? OnScreen : OffScreen;
            if (e.style.translate.value.x.value != at.x.value) e.style.translate = at;
        }
        private readonly List<Row>[] _rows = new List<Row>[Categories.Length];
        private readonly List<PcMenuAudioRow> _audio = new();
        private PcMenuScaleRow _scale; // lane B273
        private PcMenuSubtitleScaleRow _subtitleScale; // lane B282
        private PcMenuChoiceRow _speed; // lane B318: the Game speed buttons
        private readonly List<DisplayInfo> _monitors = new();
        private readonly List<Vector2Int> _resolutions = new();
        private readonly UserSettings _prefs = UserSettings.Current;
        private readonly Ui _ui;
        private FfxGame _game;
        private int _page, _row;
        private bool _inRows, _dirtySave, _open;
        private double _saveAt;
        private Row _binding;
        private Action _closeMenu;
        /// <summary>Lane B290: opens the Mods page (Settings › Mods › Mod actions); the Esc menu sets it.</summary>
        internal Action OpenModActions;
        private Row _modActionsRow;
        private static float _brightness = 1;
        private static bool _pipelineCopied;
        internal bool Preview => _page < LivePreview.Length && LivePreview[_page];
        internal int Category => _page;
        internal bool Editing => _binding != null;
        internal static bool SkipIntro => UserSettings.Effective().SkipIntro;
        internal static float Brightness => _brightness;
        /// <summary>Whether B8's "change the game folder" flow can run now (the game has started).</summary>
        internal static bool FolderChangeAvailable => GameHost.Instance is { Started: true };

        private sealed class Row
        {
            internal Button Button;
            internal VisualElement Element;
            internal Func<string> Read;
            internal Action<int> Change;
            internal Func<bool> Visible;
            internal Func<bool> EnabledWhen;
            internal PcMenuAudioRow Audio;
            internal PcMenuScaleRow Scale; // lane B273: the Interface scale slider
            internal PcMenuSubtitleScaleRow SubtitleScale; // lane B282: the Subtitle size slider
            internal PcMenuChoiceRow Choice; // lane B318: the button row (a button per choice)
            internal PcMenuModCard ModCard; // lane B357: a Settings › Mods card (header or inner setting)
            internal PcMenuModCard.SettingEntry ModSetting; // lane B357: non-null for an inner setting row
            internal string Name, Value, Text, Override;
            internal int Source;
            internal bool Pad, Enabled = true, BaseEnabled = true, IsVisible = true, CommandLine;
            // lane B54: a Controls page binding row: its column (0 Gameplay, 1 FFXU; -1 not a binding) and, for FFXU's,
            // the table's action
            internal int Column = -1;
            internal FfxuAction Ffxu;
        }
        private static bool RowAvailable(Row r) => r.Enabled && r.IsVisible;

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
            // A saved size the monitor list omitted still has to be shown, and Current (0×0) stays a choice.
            if (_prefs.Width > 0 && !_resolutions.Contains(new Vector2Int(_prefs.Width, _prefs.Height)))
                _resolutions.Add(new Vector2Int(_prefs.Width, _prefs.Height));
            _resolutions.Insert(0, Vector2Int.zero);
            // The pages share one area, stacked; the shown one is on screen and the rest are moved off it. Switching a
            // category then changes two transforms: display:none would throw a page's render data away each time and
            // rebuild (and allocate) it on the next visit.
            _stack = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
            _stack.AddToClassList("pc-page-fill");
            parent.Add(_stack); Move(_stack, false);
            for (int i = 0; i < _pages.Length; i++)
            {
                var scroll = new ScrollView();
                scroll.AddToClassList("pc-settings-scroll");
                scroll.AddToClassList("pc-page-fill");
                FfxuKeys.DisableFocusRecursive(scroll);
                scroll.usageHints = UsageHints.DynamicTransform;
                _pages[i] = scroll; _rows[i] = new List<Row>();
                _stack.Add(scroll); ShowPage(i, false);
            }
            // A command-line size, mode or monitor wins for this run: the row shows it and a step does not save over the choice.
            var runDisplay = RunDisplay;
            Choice(0, "Resolution", ResolutionText, d =>
            {
                // A hand resize ends the command line's hold, so a later step saves again.
                if (CommandLineOwnsSize) return;
                int index = _resolutions.IndexOf(new Vector2Int(_prefs.Width, _prefs.Height));
                var size = _resolutions[Cycle(index, d, _resolutions.Count)]; _prefs.Width = size.x; _prefs.Height = size.y;
                if (size.x == 0) Sizes.HoldCurrent(Screen.width, Screen.height);
                else Sizes.Expect(size.x, size.y);
                ApplyWindow(_prefs);
            }, commandLine: runDisplay.SizeFromCommandLine);
            Choice(0, "Window mode", () => RunDisplay.ModeFromCommandLine
                ? (RunDisplay.WindowMode < 0 ? ModeName(Screen.fullScreenMode) : ModeNames[RunDisplay.WindowMode])
                : _prefs.WindowMode < 0 ? ModeName(Screen.fullScreenMode) : ModeNames[_prefs.WindowMode], d =>
            {
                if (RunDisplay.ModeFromCommandLine) return;
                _prefs.WindowMode = Cycle(_prefs.WindowMode, d, Modes.Length); ApplyWindow(_prefs);
            }, commandLine: runDisplay.ModeFromCommandLine);
            Choice(0, "Monitor", () => runDisplay.MonitorFromCommandLine
                ? (runDisplay.Monitor >= 0 && runDisplay.Monitor < _monitors.Count ? _monitors[runDisplay.Monitor].name : "Current")
                : _prefs.Monitor >= 0 && _prefs.Monitor < _monitors.Count ? _monitors[_prefs.Monitor].name : "Current", d =>
            {
                if (runDisplay.MonitorFromCommandLine || _monitors.Count == 0) return;
                _prefs.Monitor = Cycle(_prefs.Monitor, d, _monitors.Count); MoveWindow(_prefs.Monitor);
            }, commandLine: runDisplay.MonitorFromCommandLine);
            Choice(0, "VSync", () => OnOff(_prefs.VSync), _ => { _prefs.VSync = !_prefs.VSync; ApplyFrameLimit(Run()); }, "vsync");
            Choice(0, "Frame limit", () => _prefs.FrameLimit < 0 ? "Unlimited" : $"{_prefs.FrameLimit} fps", d =>
            { var caps = UserSettings.FrameLimits; _prefs.FrameLimit = caps[Cycle(Array.IndexOf(caps, _prefs.FrameLimit), d, caps.Length)]; ApplyFrameLimit(Run()); }, "frame-limit");
            // lane B61 (background-power): minimized or behind another window, Save power paces Unity's frame down (read live)
            Choice(0, "In the background", () => BackgroundPolicy.Label(BackgroundPower.FullSpeed),
                _ => { if (BackgroundPower.CommandLineFullSpeed != null) return; _prefs.BackgroundFullSpeed = !_prefs.BackgroundFullSpeed; },
                commandLine: BackgroundPower.CommandLineFullSpeed != null);
            // lane B81 (min-pause): pause game and sound while minimized, and configurable unfocused frame limit (read live)
            bool pauseMinimizedPinned = BackgroundPower.CommandLinePauseMinimized != null;
            Choice(DisplayPage, "Pause while minimized", () => OnOff(BackgroundPower.PauseWhileMinimized),
                _ => { if (BackgroundPower.CommandLinePauseMinimized != null) return; _prefs.PauseWhileMinimized = !_prefs.PauseWhileMinimized; },
                commandLine: pauseMinimizedPinned);
            SettingNote(DisplayPage, "Pauses the game and its sound while minimized. Unfocused visible windows keep running.");
            bool unfocusedFpsPinned = BackgroundPower.CommandLineUnfocusedFps != null;
            Choice(DisplayPage, "Frame limit when unfocused", () => BackgroundPolicy.UnfocusedLabel(BackgroundPower.UnfocusedFps),
                d =>
                {
                    if (BackgroundPower.CommandLineUnfocusedFps != null || BackgroundPower.FullSpeed) return;
                    _prefs.UnfocusedFrameLimit = BackgroundPolicy.StepUnfocusedCap(_prefs.UnfocusedFrameLimit, d);
                },
                commandLine: unfocusedFpsPinned,
                enabledWhen: unfocusedFpsPinned ? null : () => !BackgroundPower.FullSpeed);
            SettingNote(DisplayPage, "Caps the frame rate while behind another window under Save power; never above Frame limit.");
            // lane B11 (viewport): how wide a cutscene is drawn on a wider window; past it the strips are dimmed and soft
            Choice(0, "Cutscene width", () => Viewport.CutsceneWidthNames[Mathf.Clamp(Run().CutsceneWidth, 0, 2)], d =>
            { _prefs.CutsceneWidth = Cycle(_prefs.CutsceneWidth, d, 3); ApplyGraphics(Run()); }, "cutscene-width");
            // lane B84 (battle-hud): how wide the UI lays out on landscape widescreen (live on change; portrait/below 4:3 stay B11)
            bool uiLayoutPinned = SafeArea.ParseLayout(GameSettings.Arg("ui-layout") ?? GameSettings.Arg("ui-width")) != null;
            Choice(0, "UI layout", () => SafeArea.LayoutNames[Mathf.Clamp(Run().UiLayout, 0, SafeArea.LayoutNames.Length - 1)], d =>
            { if (uiLayoutPinned) return; _prefs.UiLayout = Cycle(_prefs.UiLayout, d, SafeArea.LayoutNames.Length); ApplyGraphics(Run()); },
                commandLine: uiLayoutPinned);
            // lane B67 (live-look): the whole game's look, as F7; the frame after a step is already the other look
            Choice(GraphicsPage, "Look", () => Looks.LiveLook.Label, _ => Looks.LiveLook.Toggle("Settings"),
                commandLine: Looks.LiveLook.Pinned);
            // Below 100%: uses the active upscaler when Apply to == Movies and the game, otherwise plain bilinear stretch.
            Choice(1, "Render scale", RenderScaleText, d =>
            { _prefs.RenderScale = Mathf.Clamp(Mathf.Round((_prefs.RenderScale + d * 0.05f) * 20) / 20, 0.5f, 1); ApplyGraphics(Run()); }, "render-scale");
            Choice(1, "Glow", () => OnOff(_prefs.Glow), _ => { _prefs.Glow = !_prefs.Glow; RestoreGlow(); });
            // lane R1b / B75: read every frame by the effects; greyed and unchangeable while Classic is on
            Choice(GraphicsPage, "Pyreflies", () => Effects.Remaster.PyreflyLook.Label(_prefs),
                _ => { if (Looks.LiveLook.Classic) return; _prefs.ClassicPyreflies = !_prefs.ClassicPyreflies; },
                "pyreflies", enabledWhen: () => !Looks.LiveLook.Classic);
            // lane R6 / B75: read every frame by the foliage runtime; greyed and unchangeable while Classic is on
            Choice(GraphicsPage, "Foliage", () => Looks.Foliage.FoliageRuntime.Label(_prefs),
                d => { if (Looks.LiveLook.Classic) return; _prefs.Foliage = (Looks.Foliage.FoliageQuality)Cycle((int)_prefs.Foliage, d, 3); },
                "foliage", enabledWhen: () => !Looks.LiveLook.Classic);
            // lane R12 (kilika-woods): live-switchable hanging/climbing vines and path relief + joint plants (Remastered only)
            Choice(GraphicsPage, "Vines", () => Looks.Foliage.FoliageRuntime.VinesLabel(_prefs),
                _ => { if (Looks.LiveLook.Classic || Looks.Foliage.FoliageRuntime.ForcedVines.HasValue) return; _prefs.Vines = !_prefs.Vines; },
                "vines", enabledWhen: () => !Looks.LiveLook.Classic);
            Choice(GraphicsPage, "Path detail", () => Looks.Foliage.FoliageRuntime.PathDetailLabel(_prefs),
                _ => { if (Looks.LiveLook.Classic || Looks.Foliage.FoliageRuntime.ForcedPathDetail.HasValue) return; _prefs.PathDetail = !_prefs.PathDetail; },
                "path-detail", enabledWhen: () => !Looks.LiveLook.Classic);
            // lane R7 / B75: real-time shadows (Remastered); applied at once, greyed and unchangeable while Classic is on
            Choice(GraphicsPage, "Shadows", () => Looks.ShadowSettings.Label((_run ?? Run()).Shadows, Looks.LiveLook.Classic, GameSettings.Arg("shadows") != null), d =>
            { if (Looks.LiveLook.Classic) return; _prefs.Shadows = Cycle(_prefs.Shadows, d, 3); ApplyGraphics(Run()); },
                "shadows", enabledWhen: () => !Looks.LiveLook.Classic);
            // lane B124 (ssao-normals): screen-space ambient occlusion (Remastered only); greyed and off while Classic is on
            bool aoCommandLine = Looks.AmbientOcclusion.AmbientOcclusionSettings.CommandLineOverride().HasValue;
            Choice(GraphicsPage, "Ambient occlusion",
                () => Looks.AmbientOcclusion.AmbientOcclusionSettings.Label((_run ?? Run()).AmbientOcclusion, Looks.LiveLook.Classic, aoCommandLine),
                _ =>
                {
                    if (Looks.LiveLook.Classic || aoCommandLine) return;
                    _prefs.AmbientOcclusion = !_prefs.AmbientOcclusion;
                    ApplyGraphics(Run());
                }, commandLine: aoCommandLine, enabled: !Looks.LiveLook.ClassicOnly, enabledWhen: () => !Looks.LiveLook.Classic);
            SettingNote(GraphicsPage, Looks.AmbientOcclusion.AmbientOcclusionSettings.CostNote);
            // lane R8 / B75 / B93: read every frame by the underwater look (Clear, Atmospheric, Off: the game's);
            // greyed and unchangeable while Classic is on
            Choice(GraphicsPage, "Underwater", () => Looks.Underwater.UnderwaterRuntime.Label(_prefs),
                d => { if (Looks.LiveLook.Classic) return; _prefs.Underwater = Looks.Underwater.UnderwaterRuntime.Next(_prefs.Underwater, d); },
                "underwater", enabledWhen: () => !Looks.LiveLook.Classic);
            // lane R10 / B75: read every frame by the falling-water look; greyed and unchangeable while Classic is on
            Choice(GraphicsPage, "Falling water", () => Looks.FallingWater.FallingWaterRuntime.Label(_prefs), _ =>
            {
                if (Looks.LiveLook.Classic) return;
                _prefs.FallingWater = _prefs.FallingWater == Looks.FallingWater.FallingWaterLook.Remastered
                    ? Looks.FallingWater.FallingWaterLook.Classic : Looks.FallingWater.FallingWaterLook.Remastered;
            }, "falling-water", enabledWhen: () => !Looks.LiveLook.Classic);
            // lane R11: the water (read every frame by Looks.Water.WaterRuntime); greyed and unchangeable while Classic is on
            Choice(GraphicsPage, "Water", () => Looks.Water.WaterRuntime.Label(_prefs), d =>
            {
                if (Looks.LiveLook.Classic || Looks.Water.WaterRuntime.Forced.HasValue) return;
                _prefs.Water = Looks.Water.WaterRules.Next(_prefs.Water, d);
            }, "water", enabledWhen: () => !Looks.LiveLook.Classic);
            // lane B127: no "Reflection quality" row; Low (a quarter-size mirror) cost no less than High on test-box (the
            // second camera's own work dominates), so the one choice left is the Water row's reflections on or off
            // lane B116 (hands-smooth): load-time hand subdivision (Remastered default On, live-switchable)
            // and experimental cutscene models in field rooms only (default Off, battle always normal).
            bool smoothHandsPinned = Looks.ModelDetail.ModelDetailSettings.SmoothHandsCommandLine;
            Choice(GraphicsPage, "Smooth hands", () => Looks.ModelDetail.ModelDetailSettings.SmoothHandsLabel(_prefs), _ =>
            {
                if (Looks.LiveLook.Classic || smoothHandsPinned) return;
                _prefs.SmoothHands = !_prefs.SmoothHands;
                Looks.ModelDetail.ModelDetailSettings.NotifyChanged();
            }, commandLine: smoothHandsPinned, enabledWhen: () => !Looks.LiveLook.Classic);
            bool highDetailPinned = Looks.ModelDetail.ModelDetailSettings.HighDetailCommandLine;
            Choice(GraphicsPage, "High-detail field models", () => Looks.ModelDetail.ModelDetailSettings.HighDetailFieldLabel(_prefs), _ =>
            {
                if (Looks.LiveLook.Classic || highDetailPinned) return;
                _prefs.HighDetailFieldModels = !_prefs.HighDetailFieldModels;
                Looks.ModelDetail.ModelDetailSettings.NotifyChanged();
            }, commandLine: highDetailPinned, enabledWhen: () => !Looks.LiveLook.Classic);
            SettingNote(GraphicsPage, "Uses cutscene party models in field rooms (battle keeps normal models). Cloth is static (sleeves/skirts stay rigid) and Kimahri's fingers stay in rest pose.");
            // lane B302 (x2-models): Settings > Graphics > Character models (Yuna / Rikku FFX vs FFX-2 default outfits, both looks).
            SectionHeader(GraphicsPage, "Character models");
            bool x2YunaPinned = Looks.ModelDetail.ModelDetailSettings.YunaOutfitCommandLine;
            Choice(GraphicsPage, "Yuna", () => Looks.ModelDetail.ModelDetailSettings.YunaOutfitLabel(_prefs), _ =>
            {
                if (!Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable || x2YunaPinned) return;
                _prefs.YunaModel = Looks.ModelDetail.ModelDetailSettings.ToggleYunaOutfit(_prefs.YunaModel);
                Looks.ModelDetail.ModelDetailSettings.NotifyChanged();
            }, commandLine: x2YunaPinned && Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable,
                enabledWhen: () => Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable);
            bool x2RikkuPinned = Looks.ModelDetail.ModelDetailSettings.RikkuOutfitCommandLine;
            Choice(GraphicsPage, "Rikku", () => Looks.ModelDetail.ModelDetailSettings.RikkuOutfitLabel(_prefs), _ =>
            {
                if (!Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable || x2RikkuPinned) return;
                _prefs.RikkuModel = Looks.ModelDetail.ModelDetailSettings.ToggleRikkuOutfit(_prefs.RikkuModel);
                Looks.ModelDetail.ModelDetailSettings.NotifyChanged();
            }, commandLine: x2RikkuPinned && Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable,
                enabledWhen: () => Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable);
            SettingNote(GraphicsPage, "Uses Yuna (Gunner) and Rikku (Thief) from FFX2_Data.vbf in both Remastered and Classic looks. Story-specific FFX outfits keep their FFX model.");
            Choice(1, "Brightness", () => Mathf.RoundToInt(_prefs.Brightness * 100) + "%", d =>
            { _prefs.Brightness = Mathf.Clamp(Mathf.Round((_prefs.Brightness + d * 0.05f) * 20) / 20, 0.5f, 1.5f); _brightness = _prefs.Brightness; });
            // lane B63 / B75 (anti-aliasing): Remastered only; "Off (Classic look)", greyed and unchangeable while Classic is on
            bool aaCommandLine = Looks.AntiAliasing.AntiAliasingSettings.TryParse(GameSettings.Arg("aa"), out _);
            Choice(GraphicsPage, "Anti-aliasing",
                () => Looks.AntiAliasing.AntiAliasingSettings.Label((_run ?? Run()).AntiAliasing, Looks.LiveLook.Classic, false, Looks.AntiAliasing.AntiAliasingSettings.MsaaSupported),
                d =>
                {
                    if (Looks.LiveLook.Classic || aaCommandLine) return;
                    _prefs.AntiAliasing = Looks.AntiAliasing.AntiAliasingSettings.Step(_prefs.AntiAliasing, d, Looks.AntiAliasing.AntiAliasingSettings.MsaaSupported);
                    ApplyGraphics(Run());
                }, commandLine: aaCommandLine, enabled: !Looks.LiveLook.ClassicOnly, enabledWhen: () => !Looks.LiveLook.Classic);
            // lane B45 (upscalers): Settings > Graphics > Upscalers section
            SectionHeader(GraphicsPage, "Upscalers");
            Choice(GraphicsPage, "Upscaler", () => Run().Upscale.ShortName, d =>
            {
                int n = Looks.Upscale.UpscaleSettings.UpscalerNames.Length;
                _prefs.Upscale.Kind = (Looks.Upscale.UpscalerKind)Cycle((int)_prefs.Upscale.Kind, d, n);
                ApplyGraphics(Run());
            }, "upscaler");
            Choice(GraphicsPage, "Sharpness", () => Mathf.RoundToInt(Run().Upscale.Sharpness * 100) + "%", d =>
            {
                _prefs.Upscale.Sharpness = Mathf.Clamp01(Mathf.Round((_prefs.Upscale.Sharpness + d * 0.05f) * 20f) / 20f);
                ApplyGraphics(Run());
            }, "upscaler-sharpness", visible: () => Looks.Upscale.UpscaleSettings.UsesSharpness(Run().Upscale.Kind));
            Choice(GraphicsPage, "Anime4K quality", () => Looks.Upscale.UpscaleSettings.Anime4kVariantNames[(int)Run().Upscale.Anime4kQuality], d =>
            {
                int n = Looks.Upscale.UpscaleSettings.Anime4kVariantNames.Length;
                _prefs.Upscale.Anime4kQuality = (Looks.Upscale.Anime4kVariant)Cycle((int)_prefs.Upscale.Anime4kQuality, d, n);
                ApplyGraphics(Run());
            }, "upscaler-variant", visible: () => Looks.Upscale.UpscaleSettings.UsesAnime4kVariant(Run().Upscale.Kind));
            Choice(GraphicsPage, "Apply to", () => Looks.Upscale.UpscaleSettings.ScopeNames[(int)Run().Upscale.Scope], d =>
            {
                int n = Looks.Upscale.UpscaleSettings.ScopeNames.Length;
                _prefs.Upscale.Scope = (Looks.Upscale.UpscaleScope)Cycle((int)_prefs.Upscale.Scope, d, n);
                ApplyGraphics(Run());
            }, commandLine: GameSettings.Flag("upscale-game") || GameSettings.Arg("upscale-game") != null);
            // lane B60 (skip-fmv): "Skip FMV" button in the lower left while a movie plays (after the mouse moves)
            SectionHeader(GraphicsPage, "Movies");
            Choice(GraphicsPage, "Skip FMV button", () => OnOff(SkipFmvEffective()),
                _ => { if (SkipFmvOverridden) return; _prefs.SkipFmvButton = !_prefs.SkipFmvButton; },
                commandLine: SkipFmvOverridden);
            // lane B119 (movie-fsr3): live AMD FSR 3 30 -> 60 fps movie frame generation (default On, Remastered only)
            bool movieFgCli = Looks.FrameGen.MovieFrameGenRuntime.CliOverride.HasValue;
            Choice(GraphicsPage, "60 fps movies",
                () => Looks.FrameGen.MovieFrameGenRuntime.Label(_prefs, Looks.FrameGen.MovieFrameGenResources.HasComputeSupport),
                _ =>
                {
                    if (Looks.LiveLook.Classic || movieFgCli || !Looks.FrameGen.MovieFrameGenResources.HasComputeSupport) return;
                    _prefs.MovieFrameGen = !_prefs.MovieFrameGen;
                    Looks.FrameGen.MovieFrameGenRuntime.Apply(Run().MovieFrameGen);
                }, commandLine: movieFgCli,
                enabledWhen: () => !Looks.LiveLook.Classic && Looks.FrameGen.MovieFrameGenResources.HasComputeSupport);
            Audio("Master", () => _prefs.Master, () => _prefs.MuteMaster, (v, m) => { _prefs.Master = v; _prefs.MuteMaster = m; }, "master-volume");
            Audio("Music", () => _prefs.Music, () => _prefs.MuteMusic, (v, m) => { _prefs.Music = v; _prefs.MuteMusic = m; });
            Audio("Sound effects", () => _prefs.Effects, () => _prefs.MuteEffects, (v, m) => { _prefs.Effects = v; _prefs.MuteEffects = m; });
            Audio("Voice", () => _prefs.Voice, () => _prefs.MuteVoice, (v, m) => { _prefs.Voice = v; _prefs.MuteVoice = m; });
            Audio("Movies", () => _prefs.Movies, () => _prefs.MuteMovies, (v, m) => { _prefs.Movies = v; _prefs.MuteMovies = m; });
            Audio("Background volume", () => _prefs.Background, () => _prefs.MuteBackground, (v, m) => { _prefs.Background = v; _prefs.MuteBackground = m; });
            // lane B24 (audio-buses): music and ambience in real time (Normal) or at the game's speed; live
            Choice(AudioPage, "Music speed", () => BusSpeedText(Run().MusicAtGameSpeed, "music-speed"),
                _ => { _prefs.MusicAtGameSpeed = !_prefs.MusicAtGameSpeed; ApplyBusSpeeds(Run()); }, "music-speed");
            Choice(AudioPage, "Ambience speed", () => BusSpeedText(Run().AmbienceAtGameSpeed, "ambience-speed"),
                _ => { _prefs.AmbienceAtGameSpeed = !_prefs.AmbienceAtGameSpeed; ApplyBusSpeeds(Run()); }, "ambience-speed");
            Ui.Label(_pages[AudioPage], "ui-copy", "At a game speed above 1×, Normal keeps the music and the room's ambience at their own tempo and pitch. "
                + "Voices and sound effects always follow the game. A movie's soundtrack has its music mixed in, so it plays at the movie's speed.");
            // lane B318 (speed-16x): a button per speed instead of the left/right cycle (the owner, 2026-12-14: "we should
            // have buttons for 1/4x, 1/2x, 1x, 1.5x, 2x, 3x, 4x, 8x, 12x, 16x. Easier with buttons"). The buttons are
            // UserSettings.Speeds, the speed keys' list; the marked one is the entry nearest the saved speed.
            _speed = ChoiceRow(GamePage, "Game speed", UserSettings.SpeedLabels, () => UserSettings.SpeedIndex(_prefs.Speed), index =>
            {
                _prefs.Speed = UserSettings.Speeds[index];
                _game?.SetSpeed(Run().Speed);
            }, UserSettings.Speeds.Length / 2, "speed");
            // lane B43 (always-1x): read every frame by the effects, so it takes effect at once
            Choice(3, "Flickering lights at normal speed", () => OnOff(AlwaysAtOne.On) + (GameSettings.Arg("always-1x") != null ? " (this run)" : ""),
                _ => _prefs.AlwaysAtOne = !_prefs.AlwaysAtOne, "always-1x");
            // lane R5 / B75: read every game update; Classic turns ragdolls off, greyed and unchangeable while Classic is on
            bool? ragdollArg = ParseRagdollArg(GameSettings.Arg("ragdolls"));
            Choice(GamePage, "KO'd fighters", () => RagdollLabel(_prefs, Looks.LiveLook.Classic, ragdollArg),
                _ => { if (Looks.LiveLook.Classic || ragdollArg.HasValue) return; _prefs.Ragdolls = !_prefs.Ragdolls; },
                "ragdolls", enabledWhen: () => !Looks.LiveLook.Classic);
            // lane B52 (battle-cameras): the battle camera toolbar, read by the battle's HUD every update, so it takes effect at once
            Choice(3, "Battle camera controls", () => FFXU.Runtime.UI.Battle.BattleCameraBar.Forced is { } cameraForced ? OnOff(cameraForced) + " (this run)"
                : OnOff(_prefs.BattleCameras), _ => _prefs.BattleCameras = !_prefs.BattleCameras, "battle-cameras");
            // Optional full-party AP share (default Off): gives all party members AP at end of battle as if they had participated.
            Choice(GamePage, "AP share", () => ApShare.Label(ApShareEffective()),
                _ => { if (ApShareOverridden) return; _prefs.ApShare = !_prefs.ApShare; },
                commandLine: ApShareOverridden);
            SettingNote(GamePage, "Gives all party members AP at the end of battle as if they had participated.");
            // lane B281 (always-sensor): optional always-on Sensor (default Off), display-only.
            Choice(GamePage, "Sensor", () => AlwaysSensor.Label(AlwaysSensorEffective()),
                _ => { if (AlwaysSensorOverridden) return; _prefs.AlwaysSensor = !_prefs.AlwaysSensor; },
                commandLine: AlwaysSensorOverridden);
            SettingNote(GamePage, "Shows fiend HP, elements, statuses, and Sensor hints while aiming without a Sensor weapon. Fiends hidden from Sensor still need Scan.");
            // lane B16 / B75: Classic turns pickup toasts off (unless --pickups=toast forces them), greyed and unchangeable while Classic is on
            Choice(GamePage, "Item pickups", () => PickupsLabel(_prefs, Looks.LiveLook.Classic, PickupToasts.Forced),
                _ => { if (Looks.LiveLook.Classic && PickupToasts.Forced != true) return; _prefs.ClassicPickups = !_prefs.ClassicPickups; },
                "pickups", enabledWhen: () => !(Looks.LiveLook.Classic && PickupToasts.Forced != true));
            // lane B98 (msg-skip): Fast (1/10) (default) cuts unvoiced dialogue locks to 1/10 with a 0.15 s floor; Classic keeps the game's own
            Choice(GamePage, "Message skip", () => MessageSkip.Label(MessageSkipFastEffective()),
                _ => { if (MessageSkipOverridden) return; _prefs.ClassicMessageSkip = !_prefs.ClassicMessageSkip; },
                commandLine: MessageSkipOverridden);
            // lane B33 (cloister-skip): Ask (default) offers the panel on entering an unfinished Cloister of Trials; Off hides it
            Choice(3, "Cloister of Trials", () => Cloister.CloisterRules.AskEnabled ? "Ask" : "Off",
                _ => _prefs.CloisterSkipAsk = !_prefs.CloisterSkipAsk, "cloister-skip");
            // lane B196 (aeon-tutorial): Skip (default) skips a story tutorial as it opens; Show plays it with a Skip button
            Choice(3, "Story tutorials", () => _prefs.AutoSkipTutorials ? "Skip" : "Show",
                _ => _prefs.AutoSkipTutorials = !_prefs.AutoSkipTutorials, "tutorial-skip");
            // lane B248: the lightning dodge keeps the player's speed by default; x1 holds it like the other mini-games
            Choice(3, "Lightning dodge", () => _prefs.LightningDodgeAtOne ? "Speed x1" : "Player's speed",
                _ => _prefs.LightningDodgeAtOne = !_prefs.LightningDodgeAtOne, "lightning-dodge-1x");
            // lane B283 (blitz-techcopy): Blitzball section; auto Tech Copy (default Off)
            SectionHeader(GamePage, "Blitzball");
            Choice(GamePage, Blitz.BlitzAutoTechCopy.RowName, () => Blitz.BlitzAutoTechCopy.Label(BlitzAutoTechCopyEffective()),
                _ => { if (BlitzAutoTechCopyOverridden) return; _prefs.BlitzAutoTechCopy = !_prefs.BlitzAutoTechCopy; },
                commandLine: BlitzAutoTechCopyOverridden);
            SettingNote(GamePage, Blitz.BlitzAutoTechCopy.Note);
            Choice(3, "Skip intro · next launch", () => OnOff(_prefs.SkipIntro), _ => _prefs.SkipIntro = !_prefs.SkipIntro, "skip-intro");
            // lane B14 (save-anywhere)
            Choice(3, "Save anywhere", () => _prefs.AnywhereSaves ? "On" : "Off · pure run", _ => _prefs.AnywhereSaves = !_prefs.AnywhereSaves);
            Choice(3, "Quick save slots", () => _prefs.QuickSlots.ToString(System.Globalization.CultureInfo.InvariantCulture), d =>
                _prefs.QuickSlots = QuickSlotChoices[Cycle(Array.IndexOf(QuickSlotChoices, NearestQuickSlots(_prefs.QuickSlots)), d, QuickSlotChoices.Length)]);
            Choice(3, "Text language · restart", () => _prefs.TextLanguage.Length == 0 ? "Game default" : _prefs.TextLanguage.ToUpperInvariant(), d =>
            {
                var codes = GameSettings.GameLanguages;
                int next = Cycle(Array.IndexOf(codes, _prefs.TextLanguage) + 1, d, codes.Length + 1);
                _prefs.TextLanguage = next == 0 ? "" : codes[next - 1];
            }, "language");
            Choice(3, "Game folder", () => FolderChangeAvailable ? "Change…" : "After the game starts", _ => ChangeFolder());
            Ui.Label(_pages[3], "ui-copy", "Voice follows the game language. Story dialogue keeps its in-game settings.");
            // lane B39 (first-person-turn): the leader faces where the First person view looks
            Choice(4, "First person turns the leader", () => OnOff(_prefs.FirstPersonTurnsLeader),
                _ => _prefs.FirstPersonTurnsLeader = !_prefs.FirstPersonTurnsLeader);
            // lane B70 (click-to-move): click/tap floor to walk, click NPC/object to talk
            Choice(4, "Click to move", () => Field.ClickToMove.ClickToMoveController.Forced is { } clickForced
                ? OnOff(clickForced) + " (this run)" : OnOff(_prefs.ClickToMove),
                _ => _prefs.ClickToMove = !_prefs.ClickToMove, "click-to-move");
            BuildControlColumns();
            // lane B273/B280: the window's range (InterfaceScale), 100% = 0.8x of the size before
            ScaleRow(InterfacePage, "Interface scale");
            Choice(5, "Auto-hide cursor", () => OnOff(_prefs.AutoHideCursor), _ => _prefs.AutoHideCursor = !_prefs.AutoHideCursor);
            Choice(5, "Show FPS", () => OnOff(FpsHud.Visible), _ => { FpsHud.Visible = !FpsHud.Visible; _prefs.ShowFps = FpsHud.Visible; });
            // lane R3: the backdrop reads the mode each frame, so a change shows behind the menu at once.
            Choice(5, "Menu background", () => Looks.MenuBackgroundSettings.ModeNames[(int)PcMenuBackdrop.Settings.Mode], d =>
            {
                int modes = Looks.MenuBackgroundSettings.ModeNames.Length;
                PcMenuBackdrop.Settings.Mode = (Looks.MenuBackground)(((int)PcMenuBackdrop.Settings.Mode + d + modes) % modes);
            }, "menu-background");
            // lane B107 / B121 (drops-3d / spoils-classic): turning 3D models for dropped equipment on the battle results screen (both looks)
            bool spoils3dCli = Battle.SpoilsModelRules.CliOverride().HasValue;
            Choice(InterfacePage, "3D spoils", () => Battle.SpoilsModelRules.Label(_prefs),
                _ => { if (spoils3dCli) return; _prefs.Spoils3D = !_prefs.Spoils3D; },
                overrideArg: null, commandLine: spoils3dCli);
            // lane B96: map number beside the room map's place name (default on with F12 dev tools, off in release)
            bool? roomNumberArg = RoomMap.MapSettings.ParseSwitch(GameSettings.Arg("minimap-room-number"));
            Choice(InterfacePage, "Show room number",
                () => OnOff(roomNumberArg ?? _prefs.Minimap.ShowsRoomNumber(BuildFlavor.IsDev)),
                _ =>
                {
                    if (roomNumberArg.HasValue) return;
                    _prefs.Minimap.RoomNumber = _prefs.Minimap.ShowsRoomNumber(BuildFlavor.IsDev) ? 0 : 1;
                }, overrideArg: null, commandLine: roomNumberArg.HasValue);
            // Vanilla Sphere Grid background (default Off: shares Remastered field menu backdrop; On: deep-space cosmos)
            Choice(InterfacePage, "Vanilla sphere grid bg",
                () => SphereGridBackgroundRules.Label(_prefs.VanillaSphereGridBackground, SphereGridBackgroundRules.CliOverride),
                _ =>
                {
                    if (SphereGridBackgroundRules.CliPinned) return;
                    _prefs.VanillaSphereGridBackground = !_prefs.VanillaSphereGridBackground;
                },
                overrideArg: "vanilla-sphere-grid-bg", commandLine: SphereGridBackgroundRules.CliPinned);
            // lane B184 (subtitle-look): the soft dark band behind subtitles and other bare lines (off by default; in
            // both looks since lane B216)
            bool subtitleBgCli = MessageView.SubtitleBackgroundArg.HasValue;
            Choice(InterfacePage, "Subtitle background",
                () => OnOff(MessageView.SubtitleBackground),
                _ =>
                {
                    if (subtitleBgCli) return;
                    _prefs.SubtitleBackground = !_prefs.SubtitleBackground;
                    _ui.Messages?.SyncBands();
                }, overrideArg: null, commandLine: subtitleBgCli);
            Choice(InterfacePage, "Subtitle speaker",
                () => MessageView.SubtitleNameStyles[MessageView.SubtitleNameStyle(_prefs.SubtitleNameStyle)],
                d => _prefs.SubtitleNameStyle = (MessageView.SubtitleNameStyle(_prefs.SubtitleNameStyle)
                    + Math.Sign(d) + MessageView.SubtitleNameStyles.Length) % MessageView.SubtitleNameStyles.Length);
            SubtitleScaleRow(InterfacePage, "Subtitle size"); // lane B282: 50%-200% on top of Interface scale
            // lane B217 (autosave-chocobo): Chocobo (default), Text ("Autosaving…"), or Off
            bool autosaveIndicatorCli = AutosaveChocobo.CliPinned;
            Choice(InterfacePage, "Autosave indicator",
                () => AutosaveChocobo.ModeName(AutosaveChocobo.EffectiveMode(_prefs)),
                d =>
                {
                    if (autosaveIndicatorCli) return;
                    _prefs.AutosaveIndicator = Cycle(_prefs.AutosaveIndicator, d, AutosaveChocobo.ModeNames.Length);
                }, overrideArg: null, commandLine: autosaveIndicatorCli);
            BuildModsPage(); // lane B62
            if (DeveloperPageIndex >= 0)
            {
                DevPanelScale.RegisterDeveloperRow(() => _prefs);
                Looks.CausticGlassDeveloperRows.Register(() => PcMenuBackdrop.Settings);
                BuildDeveloperPage();
            }
            _ui.SetScale(_prefs.UiScale);
            for (int i = 0; i < _pages.Length; i++) Refresh(i, true);
        }

        // lane R3: the Developer page's rows are whatever features have added to DeveloperPage, drawn as the other
        // pages' rows are. Rows added after the menu was built appear at the next open (Show).
        private int _developerVersion = -1;
        private void BuildDeveloperPage()
        {
            int page = DeveloperPageIndex;
            _developerVersion = DeveloperPage.Version;
            _pages[page].Clear(); _rows[page].Clear();
            string section = null;
            foreach (var row in DeveloperPage.Rows)
            {
                if (row.Section != section)
                {
                    section = row.Section;
                    var header = new Label(section) { pickingMode = PickingMode.Ignore };
                    header.style.fontSize = 17; header.style.color = new Color(0.675f, 0.878f, 0.831f);
                    header.style.marginTop = 6; header.style.marginBottom = 4; header.style.flexShrink = 0;
                    _pages[page].Add(header);
                }
                Choice(page, row.Name, row.Read, row.Change);
            }
        }

        /// <summary>The run's settings: the saved ones with this run's command-line overrides, cached until a change.</summary>
        private UserSettings _run;
        private UserSettings Run() => _run = UserSettings.Effective();

        internal static string SkipFmvArgForTest;
        private static bool SkipFmvOverridden => (SkipFmvArgForTest ?? GameSettings.Arg("skip-fmv")) != null;
        private bool SkipFmvEffective() => SkipFmvArgForTest != null
            ? SkipFmvButton.SettingEnabled(_prefs.SkipFmvButton, SkipFmvArgForTest)
            : Run().SkipFmvButton;

        internal static string MessageSkipArgForTest;
        private static bool MessageSkipOverridden => MessageSkip.ParseClassic(MessageSkipArgForTest ?? GameSettings.Arg("message-skip")).HasValue;
        private bool MessageSkipFastEffective() => MessageSkip.IsFast(_prefs.ClassicMessageSkip, MessageSkipArgForTest ?? GameSettings.Arg("message-skip"));

        internal static string ApShareArgForTest;
        internal static bool ApShareFlagForTest;
        private static bool ApShareOverridden => ApShare.ResolveOverride(
            ApShareArgForTest ?? GameSettings.Arg("ap-share"),
            ApShareFlagForTest || GameSettings.Flag("ap-share")).HasValue;
        private bool ApShareEffective() => ApShare.IsEnabled(
            _prefs.ApShare,
            ApShareArgForTest ?? GameSettings.Arg("ap-share"),
            ApShareFlagForTest || GameSettings.Flag("ap-share"));

        internal static string AlwaysSensorArgForTest;
        internal static bool AlwaysSensorFlagForTest;
        private static bool AlwaysSensorOverridden => AlwaysSensor.ResolveOverride(
            AlwaysSensorArgForTest ?? GameSettings.Arg("always-sensor"),
            AlwaysSensorFlagForTest || GameSettings.Flag("always-sensor")).HasValue;
        private bool AlwaysSensorEffective() => AlwaysSensor.IsEnabled(
            _prefs.AlwaysSensor,
            AlwaysSensorArgForTest ?? GameSettings.Arg("always-sensor"),
            AlwaysSensorFlagForTest || GameSettings.Flag("always-sensor"));

        internal static string BlitzAutoTechCopyArgForTest;
        internal static bool BlitzAutoTechCopyFlagForTest;
        private static bool BlitzAutoTechCopyOverridden => Blitz.BlitzAutoTechCopy.ResolveOverride(
            BlitzAutoTechCopyArgForTest ?? GameSettings.Arg(Blitz.BlitzAutoTechCopy.ArgName),
            BlitzAutoTechCopyFlagForTest || GameSettings.Flag(Blitz.BlitzAutoTechCopy.ArgName)).HasValue;
        private bool BlitzAutoTechCopyEffective() => Blitz.BlitzAutoTechCopy.IsEnabled(
            _prefs.BlitzAutoTechCopy,
            BlitzAutoTechCopyArgForTest ?? GameSettings.Arg(Blitz.BlitzAutoTechCopy.ArgName),
            BlitzAutoTechCopyFlagForTest || GameSettings.Flag(Blitz.BlitzAutoTechCopy.ArgName));

        private string RenderScaleText()
        {
            var run = Run();
            if (run.RenderScale >= 1f) return "100%";
            int pct = Mathf.RoundToInt(run.RenderScale * 100);
            return run.Upscale.AppliesToGame ? $"{pct}% · {run.Upscale.ShortName}" : $"{pct}% · stretched";
        }

        private void SectionHeader(int page, string title)
        {
            var header = new Label(title) { pickingMode = PickingMode.Ignore };
            header.style.fontSize = 17; header.style.color = new Color(0.675f, 0.878f, 0.831f);
            header.style.marginTop = 8; header.style.marginBottom = 4; header.style.flexShrink = 0;
            _pages[page].Add(header);
        }

        private void SettingNote(int page, string text)
        {
            var note = Ui.Label(_pages[page], "ui-copy", text);
            note.AddToClassList("pc-binding-note");
            note.style.marginLeft = 13;
            note.style.marginBottom = 6;
        }

        private void Choice(int page, string name, Func<string> read, Action<int> change, string overrideArg = null, bool commandLine = false, Func<bool> visible = null, bool enabled = true, Func<bool> enabledWhen = null)
        {
            bool initialEnabled = enabled && (enabledWhen == null || enabledWhen());
            var row = new Row { Name = name, Read = read, Change = change, Visible = visible, EnabledWhen = enabledWhen, BaseEnabled = enabled, Enabled = initialEnabled, CommandLine = commandLine };
            if (enabled && (commandLine || overrideArg != null && GameSettings.Arg(overrideArg) != null)) row.Override = FromCommandLine;
            var button = new Button { focusable = false, usageHints = UsageHints.DynamicColor };
            row.Element = row.Button = button;
            button.AddToClassList("pc-setting");
            if (!initialEnabled || commandLine) button.AddToClassList("pc-binding-fixed");
            // A click on the left third steps back; anywhere else steps forward (‹ and › at the row's ends).
            button.RegisterCallback<ClickEvent>(e =>
            {
                if (!RowAvailable(row)) return;
                FocusRow(page, row);
                Change(row, e.localPosition.x < button.layout.width / 3 ? -1 : 1);
                e.StopPropagation();
            });
            _rows[page].Add(row); _pages[page].Add(button);
        }

        /// <summary>
        /// Lane B318 (speed-16x): a row of buttons, one per choice (<see cref="PcMenuChoiceRow"/>). Left/Right, the pad and
        /// the wheel pick the neighbour and apply it at once, as every Settings row changes on Left/Right (round the ends);
        /// confirm takes the next; a click picks at once (<see cref="PickChoice"/>). <paramref name="read"/> is the index chosen
        /// now, <paramref name="write"/> applies one, <paramref name="split"/> puts the buttons from that index on a line of
        /// their own where the row is narrow, and <paramref name="overrideArg"/> marks the name while the command line sets it.
        /// </summary>
        private PcMenuChoiceRow ChoiceRow(int page, string name, string[] labels, Func<int> read, Action<int> write, int split = -1, string overrideArg = null)
        {
            var row = new Row { Name = name };
            if (overrideArg != null && GameSettings.Arg(overrideArg) != null) row.Override = FromCommandLine;
            row.Choice = new PcMenuChoiceRow(_pages[page], name, labels, read, write, split, row.Override, index => PickChoice(page, row, index));
            row.Element = row.Choice.Root;
            row.Element.usageHints |= UsageHints.DynamicColor; // the selection recolours it: no re-tessellation
            row.Change = d => row.Choice.Step(d);
            _rows[page].Add(row);
            return row.Choice;
        }

        /// <summary>A click on one of a button row's buttons: the cursor goes to the row, the choice applies and is saved, as a step is.</summary>
        private void PickChoice(int page, Row row, int index)
        {
            if (!RowAvailable(row) || row.Choice == null) return;
            FocusRow(page, row);
            row.Choice.Pick(index);
            if (_binding == null) Persist(true);
            Refresh(page, false);
        }

        private void Audio(string name, Func<float> read, Func<bool> muted, Action<float, bool> write, string overrideArg = null)
        {
            var row = new Row { Name = name };
            if (overrideArg != null && (GameSettings.Arg(overrideArg) != null || GameSettings.Flag("mute"))) row.Override = FromCommandLine;
            row.Audio = new PcMenuAudioRow(_pages[AudioPage], name, read, muted, (v, m) =>
            {
                write(v, m);
                FocusRow(AudioPage, row);
                ApplyAudio(Run());
                Persist(false);
            });
            row.Element = row.Audio.Root;
            row.Element.usageHints |= UsageHints.DynamicColor; // the selection recolours it: no re-tessellation
            row.Change = d => { if (d == 0) row.Audio.ToggleMute(); else row.Audio.Step(d); };
            foreach (var child in row.Element.Query<VisualElement>().ToList()) child.focusable = false;
            _audio.Add(row.Audio);
            _rows[AudioPage].Add(row);
        }

        /// <summary>Lane B273, lane B280: the Interface scale slider row. Keys, the pad and the wheel apply each new stop
        /// at once; a held drag applies its stop on a rest or the release; confirm (and the row's "100%" button)
        /// resets to 100% (<see cref="PcMenuScaleRow"/>).
        /// Saved after the change settles.</summary>
        private void ScaleRow(int page, string name)
        {
            var row = new Row { Name = name };
            row.Scale = _scale = new PcMenuScaleRow(_pages[page], name, () => _prefs.UiScale, v =>
            {
                _prefs.UiScale = InterfaceScale.Clamp(v);
                _ui.SetScale(_prefs.UiScale);
                _subtitleScale?.Refresh(); // lane B282: its value reads on top of the new interface size
                Persist(false);
                if (_rows[page].Contains(row)
                    && (!_inRows || _page != page || _row >= _rows[page].Count || _rows[page][_row] != row))
                    FocusRow(page, row);
            });
            row.Element = row.Scale.Root;
            row.Element.usageHints |= UsageHints.DynamicColor;
            row.Change = d => { if (d == 0) row.Scale.Reset(); else row.Scale.Step(d); }; // confirm: back to 100%
            foreach (var child in row.Element.Query<VisualElement>().ToList()) child.focusable = false;
            _rows[page].Add(row);
        }

        /// <summary>Lane B282: the Subtitle size slider row (50%-200% on top of Interface scale). Steps and drags apply
        /// live; Confirm or the Reset button returns to the default (140%, lane B322). Greyed and locked when
        /// <c>--subtitle-scale</c> is set.</summary>
        private void SubtitleScaleRow(int page, string name)
        {
            bool pinned = SubtitleScale.CliPinned;
            var row = new Row { Name = name, Enabled = !pinned, BaseEnabled = !pinned };
            row.SubtitleScale = _subtitleScale = new PcMenuSubtitleScaleRow(_pages[page], name,
                () => SubtitleScale.EffectiveSetting,
                () => _prefs.UiScale,
                v =>
                {
                    if (pinned) return;
                    _prefs.SubtitleScale = SubtitleScale.Clamp(v);
                    _ui.Messages?.SyncSubtitleScale();
                    Persist(false);
                    if (_rows[page].Contains(row)) FocusRow(page, row);
                }, pinned);
            row.Element = row.SubtitleScale.Root;
            row.Element.usageHints |= UsageHints.DynamicColor;
            row.Change = d => row.SubtitleScale.Step(d);
            foreach (var child in row.Element.Query<VisualElement>().ToList()) child.focusable = false;
            _rows[page].Add(row);
        }

        /// <summary>Makes an audio row live or disabled ("Coming soon"); keyboard and pad skip disabled rows.</summary>
        internal void SetAudioAvailable(string name, bool available, string reason = "Coming soon")
        {
            foreach (var row in _rows[AudioPage])
                if (row.Name == name) { row.Enabled = available; row.Audio.SetAvailable(available, reason); }
        }

        // ---- lane B54 (controls-extra): the Controls page's two columns, Gameplay (the game's actions) and FFXU ----

        /// <summary>The Controls page's columns: Gameplay (the game's actions, keyboard then pad) and FFXU (its own keys,
        /// <see cref="FfxuKeys.Table"/>), side by side, each with its own Reset to defaults. Up and down walk the rows,
        /// left and right move to the other column, Enter or a click takes the next key.</summary>
        private void BuildControlColumns()
        {
            var columns = new VisualElement { pickingMode = PickingMode.Ignore };
            columns.AddToClassList("pc-columns");
            _pages[ControlsPage].Add(columns);
            var gameplay = Column(columns, "Gameplay");
            var ffxu = Column(columns, "FFXU");
            ColumnHeader(gameplay, "Keyboard");
            foreach (var (scan, name) in GameInput.KeyActions) Binding(gameplay, 0, name, r => { r.Source = scan; });
            ColumnHeader(gameplay, "Pad");
            foreach (var (bit, name) in GameInput.PadActions) Binding(gameplay, 0, name, r => { r.Source = bit; r.Pad = true; });
            ColumnButton(gameplay, 0, "Reset to defaults", () => { GameInput.ResetBindings(); FfxuKeys.DropConflicts(_prefs); });
            foreach (var info in FfxuKeys.Table)
                Binding(ffxu, 1, info.Label, r => { r.Ffxu = info.Action; r.Enabled = info.Rebindable; });
            ColumnButton(ffxu, 1, "Reset to defaults", () => FfxuKeys.Reset(_prefs));
            Ui.Label(ffxu, "ui-copy", "Grey keys are fixed. Camera keys count only in Third, First person or Free.").AddToClassList("pc-binding-note");
            // lane B91: the keys Lua mods bound (ffxu.keys.bind), under each mod's name
            _modKeys = new VisualElement { pickingMode = PickingMode.Ignore };
            ffxu.Add(_modKeys);
            RefreshModKeys();
        }

        private VisualElement _modKeys;
        private int _modKeysVersion = -1;

        /// <summary>Lane B91: the "Mod keys" lines, rebuilt only when a mod bound or released a key.</summary>
        private void RefreshModKeys()
        {
            if (_modKeys == null || _modKeysVersion == ModKeys.Version) return;
            _modKeysVersion = ModKeys.Version;
            _modKeys.Clear();
            if (ModKeys.Entries.Count == 0) return;
            ColumnHeader(_modKeys, "Mod keys");
            string mod = null;
            foreach (var e in ModKeys.Entries)
            {
                if (e.ModName != mod)
                {
                    mod = e.ModName;
                    var name = Ui.Label(_modKeys, "ui-copy", mod);
                    name.AddToClassList("pc-binding-note");
                    name.style.unityFontStyleAndWeight = FontStyle.Bold;
                }
                var line = Ui.Label(_modKeys, "ui-copy", $"{e.Label}   {FfxuKeys.KeyName(e.Key)}");
                line.AddToClassList("pc-binding-note");
                line.style.marginLeft = 12;
            }
            Ui.Label(_modKeys, "ui-copy", "A mod's key is set in its settings.toml ([keys]); it takes only a key nobody else uses.")
                .AddToClassList("pc-binding-note");
        }

        private static VisualElement Column(VisualElement parent, string title)
        {
            var column = new VisualElement { pickingMode = PickingMode.Ignore };
            column.AddToClassList("pc-column");
            parent.Add(column);
            var header = new Label(title) { pickingMode = PickingMode.Ignore };
            header.AddToClassList("pc-column-title");
            column.Add(header);
            return column;
        }

        private static void ColumnHeader(VisualElement column, string title)
        {
            var header = new Label(title) { pickingMode = PickingMode.Ignore };
            header.AddToClassList("pc-column-section");
            column.Add(header);
        }

        private void Binding(VisualElement column, int index, string title, Action<Row> set)
        {
            var row = new Row { Name = title, Column = index };
            set(row);
            row.Read = () => _binding == row ? (_bindingNote ?? (row.Pad ? "Press a button…" : "Press a key…"))
                : row.Column == 1 ? FfxuKeys.Shown(_prefs, row.Ffxu) : GameInput.BindingName(row.Source, row.Pad);
            row.Change = _ => { _binding = row; _bindingNote = null; };
            row.Element = row.Button = new Button { focusable = false, usageHints = UsageHints.DynamicColor };
            row.Button.RegisterCallback<ClickEvent>(e => { if (!RowAvailable(row)) return; FocusRow(ControlsPage, row); Change(row, 1); e.StopPropagation(); });
            row.Element.AddToClassList("pc-setting");
            row.Element.AddToClassList("pc-binding");
            if (!row.Enabled) row.Element.AddToClassList("pc-binding-fixed");
            _rows[ControlsPage].Add(row); column.Add(row.Element);
        }

        private void ColumnButton(VisualElement column, int index, string title, Action reset)
        {
            var row = new Row { Name = title, Column = index, Read = () => "", Change = _ => { _binding = null; _bindingNote = null; reset(); Refresh(ControlsPage, true); } };
            row.Element = row.Button = new Button { focusable = false, usageHints = UsageHints.DynamicColor };
            row.Button.RegisterCallback<ClickEvent>(e => { if (!RowAvailable(row)) return; FocusRow(ControlsPage, row); Change(row, 1); e.StopPropagation(); });
            row.Element.AddToClassList("pc-setting");
            row.Element.AddToClassList("pc-binding");
            row.Element.AddToClassList("pc-binding-reset");
            _rows[ControlsPage].Add(row); column.Add(row.Element);
        }

        /// <summary>Why the last key pressed for the row being bound was refused (held by another action), or null.</summary>
        private string _bindingNote;
        /// <summary>The conflict that refused the last capture (the self-check and the tests read it).</summary>
        internal string BindingNote => _bindingNote;

        /// <summary>
        /// The row being bound takes <paramref name="key"/> (a key row) or <paramref name="pad"/> (a pad row). A key held
        /// by the other column (a game action on a key FFXU keeps from the game, or an FFXU key on a game action's) is
        /// refused, the row says which action holds it, and the capture goes on until another key or Esc.
        /// </summary>
        internal bool CaptureBinding(bool cancel, UnityEngine.InputSystem.Key key, int pad)
        {
            if (_binding == null) return false;
            var row = _binding;
            if (cancel) { _binding = null; _bindingNote = null; Refresh(ControlsPage, true); return true; }
            if (row.Pad)
            {
                if (pad <= 0) return true;
                GameInput.Bind(row.Source, pad, true);
            }
            else
            {
                if (key == UnityEngine.InputSystem.Key.None) return true;
                string conflict;
                if (row.Column == 1) FfxuKeys.Bind(_prefs, row.Ffxu, key, out conflict);
                else conflict = ScanCode.Of(key) is int scan ? FfxuKeys.GameConflict(_prefs, scan) ?? Bound(row.Source, scan)
                    : "not a key the game knows";
                if (conflict != null)
                {
                    _bindingNote = $"{FfxuKeys.KeyName(key)}: held by {conflict}. Press another, Esc to stop";
                    Debug.Log($"ffx controls: {row.Name} not bound to {key}: held by {conflict}");
                    Refresh(ControlsPage, false);
                    return true;
                }
                Debug.Log($"ffx controls: {(row.Column == 1 ? "FFXU" : "Gameplay")} {row.Name} bound to {key}");
            }
            _binding = null; _bindingNote = null; Persist(true);
            Refresh(ControlsPage, true); return true;
        }
        private static string Bound(int action, int scan) { GameInput.Bind(action, scan, false); return null; }

        /// <summary>The self-check's way in: starts binding the FFXU row of <paramref name="action"/> as Enter would.</summary>
        internal void BeginFfxuBindingForTest(FfxuAction action)
        {
            foreach (var row in _rows[ControlsPage])
                if (row.Column == 1 && row.Ffxu == action && RowAvailable(row)) { FocusRow(ControlsPage, row); Change(row, 1); return; }
        }

        internal int ControlRowsForTest(int column) { int n = 0; foreach (var r in _rows[ControlsPage]) if (r.Column == column) n++; return n; }
        internal int SelectedColumnForTest => _inRows && _row < _rows[_page].Count ? _rows[_page][_row].Column : -2;

        /// <summary>Left or right on a binding row: the row at the same height in the other column.</summary>
        private bool SwitchColumn(int step)
        {
            var rows = _rows[_page];
            var from = rows[_row];
            if (from.Column < 0) return false;
            int target = 1 - from.Column, ordinal = 0;
            for (int i = 0; i < _row; i++) if (rows[i].Column == from.Column && RowAvailable(rows[i])) ordinal++;
            int best = -1, seen = 0;
            for (int i = 0; i < rows.Count && seen <= ordinal; i++)
                if (rows[i].Column == target && RowAvailable(rows[i])) { best = i; seen++; }
            if (best < 0) return true;
            _row = best;
            if (_pages[_page].panel != null) _pages[_page].ScrollTo(rows[_row].Element);
            Highlight();
            return true;
        }

        /// <summary>Asks B8's setup flow to pick a new game folder, then closes the menu so its screen shows.</summary>
        private void ChangeFolder()
        {
            if (!FolderChangeAvailable) return;
            try { Setup.SetupFlow.RequestChangeFolder(); }
            catch (Exception e) { Debug.LogException(e); return; }
            _closeMenu?.Invoke();
        }

        private void FocusRow(int page, Row row)
        {
            int index = _rows[page].IndexOf(row);
            if (index < 0) return;
            _page = page; _row = index; _inRows = true;
            Highlight();
        }
        private void Change(Row row, int step)
        {
            if (!RowAvailable(row)) return;
            row.Change(step);
            if (_binding == null) Persist(row.Audio == null && row.Scale == null && row.SubtitleScale == null);
            if (_page == ModsPageIndex)
            {
                if (_modsVersion != ModsPage.Version) { ReconcileModsPage(animate: _open, Now()); Refresh(ModsPageIndex, true); return; }
                if (_modsCardStateVersion != ModsPage.CardStateVersion) { SyncModsCardsInPlace(animate: _open, Now()); Refresh(ModsPageIndex, false); return; }
            }
            // Only the changed page is re-read; bindings swap, so a binding change re-reads its whole page.
            Refresh(_page, false);
        }
        internal void Show(FfxGame game, Action closeMenu)
        {
            _open = true;
            _game = game; _closeMenu = closeMenu;
            _run = UserSettings.Effective();
            if (DeveloperPageIndex >= 0 && _developerVersion != DeveloperPage.Version) { BuildDeveloperPage(); Refresh(DeveloperPageIndex, true); }
            if (_modsVersion != ModsPage.Version) { ReconcileModsPage(animate: false, Now()); Refresh(ModsPageIndex, true); }
            else if (_modsCardStateVersion != ModsPage.CardStateVersion) { SyncModsCardsInPlace(animate: false, Now()); Refresh(ModsPageIndex, false); }
            RefreshModKeys(); // lane B91
            // Values that change outside the menu (Show FPS on '-', the window mode, bindings) are read once per open.
            for (int i = 0; i < _pages.Length; i++) Refresh(i, false);
            for (int i = 0; i < _audio.Count; i++) _audio[i].Refresh();
            _scale?.Refresh(); // lane B273
            _subtitleScale?.Refresh(); // lane B282
            SetCategory(RememberedPage(_prefs.SettingsPage, Categories.Length)); // lane B182: the page shown last
        }
        /// <summary>The page to open on: the one shown last, or the first when that page no longer exists (the
        /// Developer page in a release build, a settings file from a build with more pages).</summary>
        internal static int RememberedPage(int saved, int pages) => saved >= 0 && saved < pages ? saved : 0;
        internal void Hide() { _open = false; Move(_stack, false); _binding = null; FlushSave(); }
        internal void SetCategory(int page)
        {
            Move(_stack, true);
            ShowPage(_page, false); _page = page; _row = FirstEnabled(page); _inRows = false; ShowPage(_page, true);
            Highlight(); // labels are current: they are rebuilt when a value changes, not on every visit
            if (_prefs.SettingsPage != page) { _prefs.SettingsPage = page; Persist(false); } // lane B182: remembered
        }
        /// <summary>Shows every page once, for the warm-up (the caller keeps the panel invisible).</summary>
        internal void ShowPageForWarmUp(int page)
        {
            Move(_stack, true);
            for (int i = 0; i < _pages.Length; i++) ShowPage(i, i == page);
            _page = page; Refresh(page, true);
        }
        internal int PageCount => _pages.Length;

        internal void Navigate(bool up, bool down, bool left, bool right, bool confirm, bool toggle = false)
        {
            if (!_inRows)
            {
                if (up || down) SetCategory(Cycle(_page, up ? -1 : 1, Categories.Length));
                if (right || confirm) { _inRows = true; _row = FirstEnabled(_page); Highlight(); }
                return;
            }
            var rows = _rows[_page];
            if (rows.Count == 0) return;
            if (up || down)
            {
                int n = rows.Count;
                for (int i = 0; i < n; i++)
                {
                    _row = Cycle(_row, up ? -1 : 1, n);
                    if (RowAvailable(rows[_row])) break;
                }
                // ScrollTo needs a panel (it is always attached in the player; not in a standalone test tree).
                if (_pages[_page].panel != null) _pages[_page].ScrollTo(rows[_row].Element);
                Highlight();
            }
            var row = rows[_row];
            if (row.ModCard != null)
            {
                if (row.ModSetting == null)
                {
                    if (confirm) OnModCardToggle(row.ModCard);
                    else if (right) SetModCardExpanded(row.ModCard, true);
                    else if (left) SetModCardExpanded(row.ModCard, false);
                    else if (toggle) OnModCardExpandToggle(row.ModCard);
                }
                else
                {
                    if (toggle)
                    {
                        SetModCardExpanded(row.ModCard, false);
                    }
                    else if (left || right) OnModSettingStep(row.ModCard, row.ModSetting, left ? -1 : 1);
                    else if (confirm) OnModSettingStep(row.ModCard, row.ModSetting, 1);
                }
                return;
            }
            if ((left || right) && row.Column >= 0) SwitchColumn(left ? -1 : 1);
            else if (left || right) Change(row, left ? -1 : 1);
            else if (confirm) Confirm(row);
        }
        internal bool Back()
        {
            if (!_inRows) return false;
            _inRows = false; Highlight(); return true;
        }
        /// <summary>Lane B273: the Interface scale row, for tests.</summary>
        internal PcMenuScaleRow ScaleRowForTest => _scale;
        /// <summary>Lane B282: the Subtitle size row, for tests.</summary>
        internal PcMenuSubtitleScaleRow SubtitleScaleRowForTest => _subtitleScale;
        /// <summary>Lane B318: the Game speed button row, for tests and the self-check.</summary>
        internal PcMenuChoiceRow SpeedRowForTest => _speed;
        internal string SpeedRowLayout(out bool fits) => _speed.LayoutReport(out fits);
        internal void ToggleCursorForTest() => Change(_rows[InterfacePage][1], 1);
        internal static bool? ParseRagdollArg(string arg) => arg is "on" or "On" or "true" ? true : arg is "off" or "Off" or "false" ? false : (bool?)null;

        /// <summary>Lane B75: Settings › Game › "KO'd fighters" value (Classic overrides ragdolls to Classic).</summary>
        internal static string RagdollLabel(UserSettings settings, bool classic, bool? forced = null) =>
            classic ? "Classic (Classic look)"
            : forced is bool f ? (f ? "Ragdoll" : "Classic") + " (this run)"
            : settings.Ragdolls ? "Ragdoll" : "Classic";

        /// <summary>Lane B75: Settings › Game › "Item pickups" value (Classic overrides to Classic message unless --pickups=toast forces toasts).</summary>
        internal static string PickupsLabel(UserSettings settings, bool classic, bool? forced = null) =>
            classic && forced != true ? "Classic message (Classic look)"
            : forced is bool f ? (f ? "Toast" : "Classic message") + " (this run)"
            : settings.ClassicPickups ? "Classic message" : "Toast";

        internal bool TryRowTextForTest(int page, string name, out string text)
        {
            foreach (var r in _rows[page])
                if (r.Name == name) { text = r.Button?.text ?? r.Choice?.ValueText ?? r.Scale?.ValueText ?? r.SubtitleScale?.ValueText ?? r.Text ?? ""; return true; }
            text = null; return false;
        }
        internal bool TryRowEnabledForTest(int page, string name, out bool enabled, out bool greyed)
        {
            foreach (var r in _rows[page])
                if (r.Name == name)
                {
                    enabled = r.Enabled;
                    greyed = r.Element != null && r.Element.ClassListContains("pc-binding-fixed");
                    return true;
                }
            enabled = false; greyed = false; return false;
        }
        /// <summary>Enter or the pad's South on a row: a slider row's own confirm (mute, back to 100%), else a
        /// step.</summary>
        private void Confirm(Row row) => Change(row, row.Audio != null || row.Scale != null || row.SubtitleScale != null ? 0 : 1);

        /// <summary>EditMode tests: focus a row by name and confirm on it, as Enter does.</summary>
        internal bool ConfirmRowForTest(int page, string name)
        {
            foreach (var r in _rows[page])
            {
                if (r.Name != name) continue;
                FocusRow(page, r);
                Confirm(r);
                return true;
            }
            return false;
        }

        internal IReadOnlyList<(string Name, bool CommandLine, bool Greyed)> PageRowsForTest(int page)
        {
            var list = new List<(string, bool, bool)>(_rows[page].Count);
            foreach (var r in _rows[page])
                list.Add((r.Name, r.CommandLine, r.Element != null && r.Element.ClassListContains("pc-binding-fixed")));
            return list;
        }
        internal bool FocusAndStepRowForTest(int page, string name, int step)
        {
            foreach (var r in _rows[page])
            {
                if (r.Name != name) continue;
                FocusRow(page, r);
                if (_pages[page].panel != null) _pages[page].ScrollTo(r.Element);
                if (step != 0) Change(r, step);
                return true;
            }
            return false;
        }

        private int FirstEnabled(int page)
        {
            var rows = _rows[page];
            for (int i = 0; i < rows.Count; i++) if (RowAvailable(rows[i])) return i;
            return 0;
        }

        /// <summary>Rebuilds the labels whose value changed (all of the page's when <paramref name="all"/>).</summary>
        private void Refresh(int page, bool all)
        {
            var rows = _rows[page];
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.EnabledWhen != null)
                {
                    bool en = row.BaseEnabled && row.EnabledWhen();
                    if (en != row.Enabled)
                    {
                        row.Enabled = en;
                        row.Element?.EnableInClassList("pc-binding-fixed", !en || row.CommandLine);
                        row.Text = null;
                    }
                }
                if (row.Visible != null)
                {
                    bool vis = row.Visible();
                    if (vis != row.IsVisible)
                    {
                        row.IsVisible = vis;
                        row.Element.style.display = vis ? DisplayStyle.Flex : DisplayStyle.None;
                    }
                }
                row.Choice?.Refresh(); // lane B318: its button follows the value (the speed keys change it too)
                if (row.Button == null || !row.IsVisible) continue;
                string value = row.Read();
                if (!all && row.Text != null && value == row.Value) continue;
                if (row.Text == null || value != row.Value || all)
                {
                    row.Value = value;
                    row.Text = row.Column >= 0 ? (value.Length == 0 ? row.Name : $"{row.Name}   {value}")
                        : row.Enabled ? $"{row.Name}{row.Override}    ‹  {value}  ›" : $"{row.Name}    {value}";
                }
                if (!ReferenceEquals(row.Button.text, row.Text)) row.Button.text = row.Text;
            }
            if (page == ModsPageIndex) RefreshModNotes(); // lane B62
            if (page == _page)
            {
                if (_inRows && _row >= 0 && _row < rows.Count && !RowAvailable(rows[_row]))
                    _row = FirstEnabled(page);
                Highlight();
            }
        }

        private void Highlight()
        {
            var rows = _rows[_page];
            for (int i = 0; i < rows.Count; i++)
            {
                bool selected = _inRows && i == _row;
                if (rows[i].Audio != null) rows[i].Audio.Select(selected);
                else if (rows[i].Scale != null) rows[i].Scale.Select(selected);
                else if (rows[i].SubtitleScale != null) rows[i].SubtitleScale.Select(selected);
                else if (rows[i].Choice != null) rows[i].Choice.Select(selected); // lane B318
                else if (rows[i].ModCard != null && rows[i].ModSetting == null) rows[i].ModCard.SelectHeader(selected);
                else rows[i].Element.EnableInClassList("ui-row-selected", selected);
            }
        }

        /// <summary>
        /// A speed hotkey's step: stored like choosing it on the Game page (saved, the row shows it), applied by the
        /// caller. A press, not a frame: the row's label is rebuilt here.
        /// </summary>
        internal void SetSpeed(double speed)
        {
            _prefs.Speed = speed;
            Persist(false);
            Refresh(GamePage, false);
        }

        private void Persist(bool now)
        {
            _dirtySave = true;
            _saveAt = Time.realtimeSinceStartupAsDouble + (now ? 0 : SaveDelay);
            if (now) FlushSave();
        }
        /// <summary>EditMode tests: suppress writing <c>Paths.Data/settings.json</c> when stepping rows.</summary>
        internal bool SuppressSaveForTest;

        private void FlushSave()
        {
            if (!_dirtySave) return;
            _dirtySave = false;
            if (SuppressSaveForTest) return;
            try
            {
                _prefs.Save(Paths.Data);
                // Unity opens the next launch from its own screen prefs. Keep those on the saved choice, never a
                // command-line size this run applied (that would override -screen-width next time, and forget Current).
                if (!Application.isBatchMode) WriteSavedScreenPrefs(_prefs);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { Debug.LogWarning($"ffx: could not save settings ({e.GetType().Name})"); }
        }
        private static string OnOff(bool on) => on ? "On" : "Off";
        internal static readonly int[] QuickSlotChoices = { 3, 5, 10, 15, 20, 30, 50 };
        internal static int NearestQuickSlots(int slots)
        {
            int best = QuickSlotChoices[0];
            foreach (int choice in QuickSlotChoices) if (Math.Abs(choice - slots) < Math.Abs(best - slots)) best = choice;
            return best;
        }
        private static string ModeName(FullScreenMode mode) => mode switch
        {
            FullScreenMode.FullScreenWindow => "Borderless",
            FullScreenMode.Windowed or FullScreenMode.MaximizedWindow => "Windowed",
            _ => "Fullscreen",
        };
        private static int Cycle(int i, int d, int n) => i < 0 ? d > 0 ? 0 : n - 1 : (i + d + n) % n;

        // ---- Applying settings ----

        /// <summary>This run's window: command line over the saved choice. Set before any Settings page is built.</summary>
        internal static DisplayChoice RunDisplay { get; private set; }
        internal static readonly WindowSizeWatch Sizes = new();
        internal static FullscreenToggle Fullscreen;
        private static DisplayInfo _lastWindowedDisplay;
        private static bool _hasLastWindowedDisplay;
        /// <summary>The command line still owns the size: no hand resize has settled away from it.</summary>
        internal static bool CommandLineOwnsSize => Sizes.CommandLineOwns;

#if UNITY_EDITOR
        internal static void ResetDisplayForTest()
        {
            RunDisplay = default;
            Fullscreen = default;
            _apply = default;
            _lastWindowedDisplay = default;
            _hasLastWindowedDisplay = false;
            ReleasePrefsOnQuit = false;
        }

        internal static void SetRunDisplayForTest(DisplayChoice choice) => RunDisplay = choice;
#endif

        private string ResolutionText()
        {
            if (CommandLineOwnsSize)
                return RunDisplay.ForcesSize ? $"{RunDisplay.Width} × {RunDisplay.Height}" : "Current";
            // Current stays Current until a drag or a saved hand resize. The live window size is not a choice.
            if (_prefs.Width <= 0 && Sizes.SavedWidth <= 0 && !Sizes.Dragging)
                return "Current";
            if (Sizes.Live && (Sizes.LiveWidth != _prefs.Width || Sizes.LiveHeight != _prefs.Height))
                return $"{Sizes.LiveWidth} × {Sizes.LiveHeight}";
            return _prefs.Width <= 0 ? "Current" : $"{_prefs.Width} × {_prefs.Height}";
        }

        /// <summary>A settled windowed resize, from the keeper. Does not apply a size: the window is already there.</summary>
        internal static void ObserveWindow(int width, int height, bool windowed, double now)
        {
            // Every frame: the size only. The place and display are read when the window leaves windowed mode (F11,
            // Settings), not here: Screen.mainWindowDisplayInfo marshals the display's name, a new string each call.
            if (windowed && !_apply.Pending)
                Fullscreen.ObserveWindowed(width, height, true, false, 0, 0);
            if (!Sizes.Observe(width, height, windowed, now)) return;
            var prefs = UserSettings.Current;
            prefs.Width = Sizes.SavedWidth;
            prefs.Height = Sizes.SavedHeight;
            prefs.Save(Paths.Data);
            if (!Application.isBatchMode) WriteSavedScreenPrefs(prefs);
            Debug.Log($"ffx: display: resize saved {prefs.Width}x{prefs.Height}");
        }

        /// <summary>The Resolution row's save, also used by the display self-check. A command-line size is not applied.</summary>
        internal static void SaveDisplaySize(int width, int height)
        {
            var prefs = UserSettings.Current;
            prefs.Width = width;
            prefs.Height = height;
            prefs.Save(Paths.Data);
            if (!RunDisplay.SizeFromCommandLine) { Sizes.Expect(width, height); ApplyWindow(prefs); }
            if (!Application.isBatchMode) WriteSavedScreenPrefs(prefs);
            Debug.Log($"ffx: display: settings saved {prefs.Width}x{prefs.Height}");
        }

        /// <summary>The window, frame pacing, volume and UI scale, before the first scene (no game needed).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyBeforeFirstFrame()
        {
            if (Application.isBatchMode) return;
            var saved = UserSettings.Current;
            RunDisplay = DisplayChoice.Resolve(saved.Width, saved.Height, saved.WindowMode, saved.Monitor, Environment.GetCommandLineArgs());
            Sizes.SavedWidth = saved.Width;
            Sizes.SavedHeight = saved.Height;
            if (RunDisplay.SizeFromCommandLine && RunDisplay.ForcesSize) Sizes.CommandLine(RunDisplay.Width, RunDisplay.Height);
            else if (saved.Width > 0 && saved.Height > 0) Sizes.Expect(saved.Width, saved.Height);
            if (UnityEngine.Object.FindAnyObjectByType<WindowSizeKeeper>() == null)
            {
                var keeper = new GameObject("FFXU window size") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(keeper);
                keeper.AddComponent<WindowSizeKeeper>();
            }
            var s = UserSettings.Effective();
            ApplyFrameLimit(s); ApplyWindow(RunDisplay); ApplyGraphics(s); ApplyAudio(s);
            Looks.LiveLook.Changed -= OnLookChanged;
            Looks.LiveLook.Changed += OnLookChanged;
            FpsHud.Visible = FpsHud.Visible || s.ShowFps;
            if (RunDisplay.ForcesMonitor && RunDisplay.Monitor != CurrentMonitor()) MoveWindow(RunDisplay.Monitor);
            // SetResolution writes Unity's screen prefs. Put the saved choice back so a command-line run does not
            // become the next launch's opening size, and so a saved size is what the window opens at (no flash).
            WriteSavedScreenPrefs(saved);
            Application.quitting -= WriteSavedOnQuit;
            Application.quitting += WriteSavedOnQuit;
            GameHost.FocusChanged -= OnFocus;
            GameHost.FocusChanged += OnFocus;
            string source = RunDisplay.AnyFromCommandLine ? "command line" : RunDisplay.ForcesSize || RunDisplay.ForcesMode || RunDisplay.ForcesMonitor ? "saved" : "current";
            Debug.Log($"ffx: display: applying {(RunDisplay.ForcesSize ? $"{RunDisplay.Width}x{RunDisplay.Height}" : "current")} "
                + $"mode {(RunDisplay.ForcesMode ? ModeNames[RunDisplay.WindowMode] : "current")} "
                + $"monitor {(RunDisplay.ForcesMonitor ? RunDisplay.Monitor.ToString() : "current")} ({source}; "
                + $"saved {(saved.Width > 0 ? $"{saved.Width}x{saved.Height}" : "current")})");
        }

        /// <summary>A display self-check restores Unity's screen prefs on quit, so the shared box is not left on a test size.</summary>
        internal static bool ReleasePrefsOnQuit;
        private static void WriteSavedOnQuit()
        {
            if (ReleasePrefsOnQuit) ReleaseScreenPrefs();
            else WriteSavedScreenPrefs(UserSettings.Current);
        }

        internal static void ReleaseScreenPrefs()
        {
            PlayerPrefs.DeleteKey(PrefWidth);
            PlayerPrefs.DeleteKey(PrefHeight);
            PlayerPrefs.DeleteKey(PrefWidthDefault);
            PlayerPrefs.DeleteKey(PrefHeightDefault);
            PlayerPrefs.DeleteKey(PrefNative);
            PlayerPrefs.DeleteKey(PrefFull);
            PlayerPrefs.DeleteKey(PrefMonitor);
            PlayerPrefs.Save();
        }

        /// <summary>The game-dependent settings, once the game has started (speed is applied by the host).</summary>
        internal static void ApplyBeforeGame(UserSettings settings)
        {
            ApplyFrameLimit(settings); ApplyGraphics(settings); ApplyAudio(settings);
        }

        /// <summary>The native per-channel levels; call once the game runs, and on change only.</summary>
        internal static void ApplyGameVolumes(FfxGame game, UserSettings s)
        {
            if (game == null || !game.IsRunning) return;
            game.SetAudioVolume(AudioVolume.Music, Level(s.Music, s.MuteMusic));
            game.SetAudioVolume(AudioVolume.Sfx, Level(s.Effects, s.MuteEffects));
            game.SetAudioVolume(AudioVolume.Voice, Level(s.Voice, s.MuteVoice));
        }
        private static int Level(float value, bool muted) => muted ? 0 : Mathf.Clamp(Mathf.RoundToInt(value * 100), 0, 100);

        private static int CurrentMonitor()
        {
            var displays = new List<DisplayInfo>(); Screen.GetDisplayLayout(displays);
            var current = Screen.mainWindowDisplayInfo;
            for (int i = 0; i < displays.Count; i++) if (displays[i].Equals(current)) return i;
            return -1;
        }
        // lane B61: through BackgroundPower, which keeps the player's pace for the window's return while it's in the background
        private static void ApplyFrameLimit(UserSettings s) => BackgroundPower.SetPlayerPace(s.FrameLimit, s.VSync);
        private static void ApplyWindow(UserSettings s)
        {
            var saved = DisplayChoice.FromSaved(s.Width, s.Height, s.WindowMode, s.Monitor);
            var run = RunDisplay;
            // A field the command line owns stays as this run applied it, even if another field is changed in Settings.
            ApplyWindow(new DisplayChoice(
                run.SizeFromCommandLine ? run.Width : saved.Width,
                run.SizeFromCommandLine ? run.Height : saved.Height,
                run.ModeFromCommandLine ? run.WindowMode : saved.WindowMode,
                run.MonitorFromCommandLine ? run.Monitor : saved.Monitor,
                false, false, false));
        }

        private static void MonitorSize(out int width, out int height)
        {
            var disp = Screen.mainWindowDisplayInfo;
            if (disp.width >= 320 && disp.height >= 240) { width = disp.width; height = disp.height; return; }
            var cur = Screen.currentResolution;
            width = cur.width >= 320 ? cur.width : Screen.width;
            height = cur.height >= 240 ? cur.height : Screen.height;
        }

        private static void ApplyWindow(DisplayChoice choice)
        {
            if (choice.ForcesSize || choice.ForcesMode)
            {
                var mode = choice.ForcesMode ? Modes[choice.WindowMode] : Screen.fullScreenMode;
                if (mode == FullScreenMode.ExclusiveFullScreen && Application.platform != RuntimePlatform.WindowsPlayer) mode = FullScreenMode.FullScreenWindow;
                int width = choice.Width > 0 ? choice.Width : Screen.width;
                int height = choice.Height > 0 ? choice.Height : Screen.height;
                if (mode == FullScreenMode.FullScreenWindow && !choice.SizeFromCommandLine)
                {
                    if (!FullscreenToggle.IsFullscreen(Screen.fullScreenMode) && Screen.width >= 320 && Screen.height >= 240)
                    {
                        bool hasPos = !Application.isBatchMode;
                        Vector2Int pos = hasPos ? Screen.mainWindowPosition : default;
                        Fullscreen.ObserveWindowed(Screen.width, Screen.height, true, hasPos, pos.x, pos.y);
                        if (hasPos)
                        {
                            var disp = Screen.mainWindowDisplayInfo;
                            if (disp.width > 0 && disp.height > 0) { _lastWindowedDisplay = disp; _hasLastWindowedDisplay = true; }
                        }
                    }
                    MonitorSize(out int mw, out int mh);
                    if (mw >= 320 && mh >= 240) { width = mw; height = mh; }
                }
                else if (mode == FullScreenMode.Windowed && choice.Width <= 0 && Fullscreen.HasLastWindowed)
                {
                    width = Fullscreen.LastWindowedWidth;
                    height = Fullscreen.LastWindowedHeight;
                }
                // Already there: a second SetResolution flashes. Current (no size, no mode) is left as the window opened.
                // A Wayland configure can put the opening size back; FinishRequestedWindow re-applies that configure.
                if (_apply.Request(width, height, (int)mode, Screen.width, Screen.height, (int)Screen.fullScreenMode,
                        Time.realtimeSinceStartupAsDouble))
                    Screen.SetResolution(width, height, mode);
            }
            if (choice.ForcesMonitor && choice.Monitor != CurrentMonitor()) MoveWindow(choice.Monitor);
        }

        /// <summary>
        /// Lane B155 (f11-movie-fill): F11 switches between windowed and borderless fullscreen (monitor size),
        /// returning to the last windowed size and place, and saves the mode the way Settings › Display does.
        /// </summary>
        internal static FullscreenToggle.Target ToggleFullscreen()
        {
            ToggleSource(_apply, Screen.fullScreenMode, Screen.width, Screen.height,
                out var currentMode, out int screenW, out int screenH, out bool live);
            MonitorSize(out int monW, out int monH);
            bool hasPos = live && !Application.isBatchMode && !FullscreenToggle.IsFullscreen(currentMode);
            Vector2Int pos = hasPos ? Screen.mainWindowPosition : default;
            if (hasPos)
            {
                var disp = Screen.mainWindowDisplayInfo;
                if (disp.width > 0 && disp.height > 0) { _lastWindowedDisplay = disp; _hasLastWindowedDisplay = true; }
            }
            return ToggleFullscreenCore(currentMode, screenW, screenH, monW, monH,
                hasPos, pos.x, pos.y, Time.realtimeSinceStartupAsDouble, applyScreen: !Application.isBatchMode);
        }

        /// <summary>
        /// The window F11 starts from. A request still on its way counts as done: its mode and its size. A quick
        /// press during a switch back to windowed must not take the live (still fullscreen) size, or its (0, 0)
        /// place, as the windowed size to come back to. <paramref name="live"/> is false while a request is pending.
        /// </summary>
        internal static void ToggleSource(in WindowApply apply, FullScreenMode liveMode, int liveW, int liveH,
            out FullScreenMode mode, out int width, out int height, out bool live)
        {
            live = !apply.Pending;
            mode = live ? liveMode : (FullScreenMode)apply.Mode;
            width = live ? liveW : apply.Width;
            height = live ? liveH : apply.Height;
        }

        /// <summary>Testable core of <see cref="ToggleFullscreen"/> (saves settings and optionally applies Screen.SetResolution).</summary>
        internal static FullscreenToggle.Target ToggleFullscreenCore(FullScreenMode currentMode, int screenW, int screenH,
            int monitorW, int monitorH, bool hasPos, int posX, int posY, double now, bool applyScreen)
        {
            var prefs = UserSettings.Current;
            var target = Fullscreen.Toggle(currentMode, screenW, screenH, monitorW, monitorH,
                prefs.Width, prefs.Height, hasPos, posX, posY, now);

            if (!RunDisplay.ModeFromCommandLine)
            {
                prefs.WindowMode = target.WindowMode;
                try
                {
                    prefs.Save(Paths.Data);
                    if (applyScreen) WriteSavedScreenPrefs(prefs);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                { Debug.LogWarning($"ffx: could not save settings ({e.GetType().Name})"); }
            }
            else
            {
                RunDisplay = RunDisplay.WithWindowMode(target.WindowMode);
            }

            if (target.ScreenMode == FullScreenMode.Windowed)
            {
                if (prefs.Width > 0 && prefs.Height > 0) Sizes.Expect(target.Width, target.Height);
                else Sizes.HoldCurrent(target.Width, target.Height, now);
            }

            if (applyScreen && _apply.Request(target.Width, target.Height, (int)target.ScreenMode,
                    screenW, screenH, (int)currentMode, now))
            {
                Screen.SetResolution(target.Width, target.Height, target.ScreenMode);
            }

            Ui.Instance?.Pause?.Options?.DisplayModeChanged();
            Debug.Log($"ffx: display: F11 -> {ModeNames[target.WindowMode]} ({target.Width}x{target.Height})");
            return target;
        }

        internal void DisplayModeChanged()
        {
            if (!_open) return;
            Refresh(DisplayPage, false);
        }

        // Unity's player reads these before any script and they beat -screen-width. They must stay on the saved choice.
        private const string PrefWidth = "Screenmanager Resolution Width";
        private const string PrefHeight = "Screenmanager Resolution Height";
        private const string PrefWidthDefault = "Screenmanager Resolution Width Default";
        private const string PrefHeightDefault = "Screenmanager Resolution Height Default";
        private const string PrefNative = "Screenmanager Resolution Use Native";
        private const string PrefFull = "Screenmanager Fullscreen mode";
        private const string PrefMonitor = "UnitySelectMonitor";

        private static void WriteSavedScreenPrefs(UserSettings saved)
        {
            if (saved.Width >= 320 && saved.Height >= 240)
            {
                PlayerPrefs.SetInt(PrefWidth, saved.Width);
                PlayerPrefs.SetInt(PrefHeight, saved.Height);
                PlayerPrefs.SetInt(PrefWidthDefault, saved.Width);
                PlayerPrefs.SetInt(PrefHeightDefault, saved.Height);
                PlayerPrefs.SetInt(PrefNative, 0);
            }
            else
            {
                PlayerPrefs.DeleteKey(PrefWidth);
                PlayerPrefs.DeleteKey(PrefHeight);
                PlayerPrefs.DeleteKey(PrefWidthDefault);
                PlayerPrefs.DeleteKey(PrefHeightDefault);
                PlayerPrefs.DeleteKey(PrefNative);
            }
            if (saved.WindowMode >= 0 && saved.WindowMode < Modes.Length)
                PlayerPrefs.SetInt(PrefFull, (int)Modes[saved.WindowMode]);
            else PlayerPrefs.DeleteKey(PrefFull);
            if (saved.Monitor >= 0) PlayerPrefs.SetInt(PrefMonitor, saved.Monitor);
            else PlayerPrefs.DeleteKey(PrefMonitor);
            PlayerPrefs.Save();
        }
        private static WindowApply _apply;

        /// <summary>A self-check's windowed resize, through the same apply as Settings. Does not save by itself.</summary>
        internal static void RequestWindowed(int width, int height)
        {
            if (_apply.Request(width, height, (int)FullScreenMode.Windowed, Screen.width, Screen.height, (int)Screen.fullScreenMode,
                    Time.realtimeSinceStartupAsDouble))
                Screen.SetResolution(width, height, FullScreenMode.Windowed);
        }

        /// <summary>
        /// The compositor's configure is the authority. Re-apply once when it reports a size that is not the request,
        /// until the window matches or the request expires. No allocation. A command-line run puts the saved prefs back
        /// when the request ends, because SetResolution writes Unity's screen prefs.
        /// </summary>
        internal static void FinishRequestedWindow(double now)
        {
            if (_apply.Pending)
            {
                int width = _apply.Width, height = _apply.Height, mode = _apply.Mode;
                if (_apply.OnConfigure(Screen.width, Screen.height, (int)Screen.fullScreenMode, now))
                {
                    Debug.Log($"ffx: display: configure {Screen.width}x{Screen.height} undid {width}x{height}; applying again");
                    Screen.SetResolution(width, height, (FullScreenMode)mode);
                    return;
                }
                if (!_apply.Pending && Sizes.CommandLineOwns)
                    WriteSavedScreenPrefs(UserSettings.Current);
            }
            if (!Application.isBatchMode && Fullscreen.ShouldRestorePosition(_apply.Pending, Screen.fullScreenMode, now, out int rx, out int ry))
                RestoreWindowedPosition(rx, ry);
        }

        private static void RestoreWindowedPosition(int x, int y)
        {
            var disp = _hasLastWindowedDisplay ? _lastWindowedDisplay : Screen.mainWindowDisplayInfo;
            var displays = new List<DisplayInfo>();
            Screen.GetDisplayLayout(displays);
            bool found = false;
            for (int i = 0; i < displays.Count; i++)
                if (displays[i].Equals(disp)) { disp = displays[i]; found = true; break; }
            if (!found) disp = Screen.mainWindowDisplayInfo;
            if (disp.width <= 0 || disp.height <= 0) return;
            var work = disp.workArea;
            if (work.width > 0 && work.height > 0)
            {
                x = Mathf.Clamp(x, work.x, Math.Max(work.x, work.x + work.width - 120));
                y = Mathf.Clamp(y, work.y, Math.Max(work.y, work.y + work.height - 80));
            }
            Screen.MoveMainWindowTo(disp, new Vector2Int(x, y));
        }

        private static void MoveWindow(int index)
        {
            var displays = new List<DisplayInfo>(); Screen.GetDisplayLayout(displays);
            if (index < displays.Count) Screen.MoveMainWindowTo(displays[index], new Vector2Int(0, 0));
        }
        /// <summary>Lane R7: the Shadows level for this run only (checks; the saved setting is unchanged).</summary>
        internal static void ApplyShadowsForRun(int level)
        {
            var s = UserSettings.Effective();
            s.Shadows = level;
            ApplyGraphics(s);
        }

        internal static void SetRenderScaleForTest(float renderScale)
        {
            var s = UserSettings.Effective();
            s.RenderScale = Mathf.Clamp(renderScale, 0.5f, 1f);
            ApplyGraphics(s);
        }

        internal static void ApplyAntiAliasingForTest(Looks.AntiAliasing.AntiAliasingMode? mode)
        {
            Looks.AntiAliasing.AntiAliasingRuntime.SetOverride(mode, ApplyGraphics);
        }

        internal static void ApplyAmbientOcclusionForTest(bool? enabled)
        {
            Looks.AmbientOcclusion.AmbientOcclusionRuntime.SetOverride(enabled);
        }

        private static readonly int OnLookChangedSlot = Looks.LiveLookProfile.Register("FFXU.LiveLook.Options");

        /// <summary>
        /// Lane B67: a look switch (F7 or the row) re-applies the pipeline fields the look decides (shadows, MSAA) on the
        /// frame of the press. The runtime copy of the pipeline asset already exists in a run that can switch, so no
        /// pipeline is made here.
        /// </summary>
        private static void OnLookChanged(bool classic)
        {
            using (Looks.LiveLookProfile.Enter(OnLookChangedSlot))
            {
                ApplyGraphics(UserSettings.Effective());
                if (Ui.Instance?.Pause?.Options is { } options) options.LookChanged(classic);
            }
        }

        /// <summary>The setting follows the switch (saved when it settles, as a speed step is); open rows refresh live.</summary>
        internal void LookChanged(bool classic)
        {
            if (_prefs.ClassicLook != classic) { _prefs.ClassicLook = classic; Persist(false); }
            // lane B75: skip off-screen UI Toolkit text mutations while Settings is closed (Show refreshes all pages on open)
            if (!_open) return;
            Refresh(GraphicsPage, false);
            Refresh(GamePage, false);
        }

        private static void ApplyGraphics(UserSettings s)
        {
            Viewport.CutsceneSetting = (CutsceneWidth)Mathf.Clamp(s.CutsceneWidth, 0, 2);
            SafeArea.SetLayout((UiLayout)Mathf.Clamp(s.UiLayout, 0, SafeArea.LayoutNames.Length - 1));
            _brightness = s.Brightness;
            Looks.Upscale.UpscalerRuntime.Apply(s.Upscale);
            Looks.FrameGen.MovieFrameGenRuntime.Apply(s.MovieFrameGen);
            // Render scale, Shadows, and MSAA apply to a runtime copy of the pipeline asset; post AA and game upscaling run in LookPasses.
            // lane B67: a run whose look can switch keeps the runtime copy from the start, so a switch to Remastered
            // (shadows, MSAA) never makes a new pipeline on the frame of the press
            if (Mathf.Approximately(s.RenderScale, 1) && !_pipelineCopied && !Looks.LiveLook.Switchable
                && !Looks.ShadowSettings.ChangesPipeline(s)
                && !Looks.AntiAliasing.AntiAliasingRuntime.ChangesPipeline(s))
            {
                Looks.ShadowSettings.Apply(s, null);
                Looks.AntiAliasing.AntiAliasingRuntime.Apply(s, null);
                Looks.AmbientOcclusion.AmbientOcclusionRuntime.Apply(s, null);
                return;
            }
            // A runtime copy of the pipeline asset: the tracked asset is never changed (the editor would save it).
            if (!_pipelineCopied && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset shipped)
            {
                var copy = UnityEngine.Object.Instantiate(shipped);
                copy.name = shipped.name + " (runtime)";
                GraphicsSettings.defaultRenderPipeline = copy;
                QualitySettings.renderPipeline = copy;
                _pipelineCopied = true;
            }
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp && _pipelineCopied)
            {
                urp.renderScale = s.RenderScale;
                Looks.ShadowSettings.Apply(s, urp); // lane R7
                Looks.AntiAliasing.AntiAliasingRuntime.Apply(s, urp); // lane B63
                Looks.AmbientOcclusion.AmbientOcclusionRuntime.Apply(s, urp); // lane B124
            }
            else
            {
                Looks.ShadowSettings.Apply(s, null);
                Looks.AntiAliasing.AntiAliasingRuntime.Apply(s, null);
                Looks.AmbientOcclusion.AmbientOcclusionRuntime.Apply(s, null);
            }
        }
        private static bool _focused = true;
        private static void OnFocus(bool focused) { _focused = focused; ApplyAudio(UserSettings.Effective()); }
        private static string BusSpeedText(bool gameSpeed, string arg) =>
            (gameSpeed ? "Game speed" : "Normal") + (GameSettings.Arg(arg) != null ? " (this run)" : "");

        /// <summary>Music and ambience in real time or at the game's speed (process-wide, applied at the next block).</summary>
        internal static void ApplyBusSpeeds(UserSettings s)
        {
            FfxGame.SetAudioRealtime(FfxGame.MusicBus, !s.MusicAtGameSpeed);
            FfxGame.SetAudioRealtime(FfxGame.AmbienceBus, !s.AmbienceAtGameSpeed);
        }

        /// <summary>The share of the volume that leaves the game: Master (0 when muted) × Background (0 when muted) while
        /// the window hasn't the focus.</summary>
        internal static float OutputGain(UserSettings s, bool focused)
        {
            float master = s.MuteMaster ? 0 : s.Master;
            float background = s.MuteBackground ? 0 : s.Background;
            return master * (focused ? 1 : background);
        }

        /// <summary>
        /// Master and Background, in two places that never both scale one sound: the AudioListener for the clip sources
        /// (replacement tracks and movies), and <see cref="GameAudio.Gain"/> for the game's mix, which Unity's listener
        /// volume doesn't reach (lane B34: it scales a source before its filters, and GameAudio writes the mix in its
        /// filter). A muted run (AudioPolicy) keeps the listener at 0. The game's master stays at its own level.
        /// Movies scale a replacement movie's soundtrack (MovieView.Volume).
        /// </summary>
        private static void ApplyAudio(UserSettings s)
        {
            ApplyBusSpeeds(s);
            float gain = OutputGain(s, _focused);
            AudioListener.volume = AudioPolicy.Muted ? 0 : gain;
            GameAudio.Gain = gain;
            if (Media.MovieView.Instance is { } movies) movies.Volume = s.MuteMovies ? 0 : s.Movies;
            if (GameHost.Instance is { Started: true, Game: { } game } && _gameVolumes != Key(s))
            {
                _gameVolumes = Key(s);
                ApplyGameVolumes(game, s);
            }
        }
        private static long _gameVolumes = -1;
        private static long Key(UserSettings s) => Level(s.Music, s.MuteMusic) | (long)Level(s.Effects, s.MuteEffects) << 8 | (long)Level(s.Voice, s.MuteVoice) << 16;

        private void RestoreGlow()
        {
            if (_prefs.Glow && GameHost.Instance?.View.Current is { } s) ClassicMaterials.SetLook(s.Look);
        }

        // ---- lane B62 / B357 (lua-mods / mods-ui): Settings › Mods ----

        // Fixed top controls ("Lua mods", status, "Mod actions", "Allow cheat mods"), an animated card container
        // (one PcMenuModCard per mod, reconciled in place by Id), and footer rows ("Reload all mods", "Mods folder").
        // Toggle and expand never bump ModsPage.Version and never destroy existing card VisualElements.
        private int _modsVersion = -1, _modsCardStateVersion = -1;
        private bool _modsShellBuilt, _modsAnimating;
        private Label _modsStatus;
        private VisualElement _modCardsHost, _modFooterHost;
        private readonly List<Row> _modsTopRows = new();
        private readonly List<PcMenuModCard> _modCards = new();
        private readonly List<Row> _modsFooterRows = new();
        private readonly HashSet<string> _expandedModIds = new(StringComparer.Ordinal);
        private PcMenuModCard _scrollOpeningCard;
        private double _lastTickNow;

        private double Now() => _lastTickNow > 0 ? _lastTickNow : Time.realtimeSinceStartupAsDouble;

        internal IReadOnlyList<PcMenuModCard> ModCardsForTest => _modCards;
        internal int FocusedRowIndexForTest => _inRows ? _row : -1;
        internal string FocusedRowNameForTest => _inRows && _row >= 0 && _row < _rows[_page].Count ? _rows[_page][_row].Name : "";
        internal PcMenuModCard FocusedModCardForTest => _inRows && _row >= 0 && _row < _rows[_page].Count ? _rows[_page][_row].ModCard : null;
        internal string FocusedModSettingKeyForTest => _inRows && _row >= 0 && _row < _rows[_page].Count ? _rows[_page][_row].ModSetting?.Key : null;

        private void BuildModsPage()
        {
            if (!_modsShellBuilt)
            {
                int page = ModsPageIndex;
                _pages[page].Clear();
                _rows[page].Clear();
                _modsTopRows.Clear();
                Choice(page, "Lua mods", ModsSwitchText, _ => _prefs.Mods = !_prefs.Mods,
                    commandLine: GameSettings.Flag("no-mods") || GameSettings.Flag("mods"));
                _modsTopRows.Add(_rows[page][_rows[page].Count - 1]);
                _modsStatus = Ui.Label(_pages[page], "ui-copy", ModsPage.Status);
                // lane B290: the mods' actions (the same page as Esc › Mods) and the cheat gate
                Choice(page, "Mod actions", ModActionsText, _ => OpenModActions?.Invoke(), enabledWhen: () => ModActions.Count > 0);
                _modActionsRow = _rows[page][_rows[page].Count - 1];
                _modsTopRows.Add(_modActionsRow);
                Choice(page, "Allow cheat mods", () => _prefs.AllowCheatMods ? "On" : GameSettings.Flag("allow-cheat-mods") ? "On (this run)" : "Off",
                    _ => _prefs.AllowCheatMods = !_prefs.AllowCheatMods, commandLine: GameSettings.Flag("allow-cheat-mods"));
                _modsTopRows.Add(_rows[page][_rows[page].Count - 1]);

                _modCardsHost = new VisualElement { name = "mods-cards-host" };
                _modCardsHost.AddToClassList("pc-mod-cards-host");
                _pages[page].Add(_modCardsHost);

                _modFooterHost = new VisualElement { name = "mods-footer-host" };
                _modFooterHost.AddToClassList("pc-mod-footer-host");
                _pages[page].Add(_modFooterHost);

                Ui.Label(_pages[page], "ui-copy", "Mods are Lua scripts in the mods folder of FFXU's data folder. They read the game's state, "
                    + "show a panel or a toast, and can change the game speed, pause or quick save. A broken mod stops alone; its error shows here.");
                _modsShellBuilt = true;
            }
            ReconcileModsPage(animate: false, Now());
        }

        private void CaptureModsFocus(out string cardId, out string settingKey, out string rowName)
        {
            cardId = null; settingKey = null; rowName = null;
            if (_page != ModsPageIndex || !_inRows || _row < 0 || _row >= _rows[ModsPageIndex].Count) return;
            var cur = _rows[ModsPageIndex][_row];
            if (cur.ModCard != null)
            {
                cardId = cur.ModCard.Id;
                settingKey = cur.ModSetting?.Key;
            }
            else
            {
                rowName = cur.Name;
            }
        }

        private void ReconcileModsPage(bool animate, double now)
        {
            if (!_modsShellBuilt) { BuildModsPage(); return; }
            CaptureModsFocus(out string focusCardId, out string focusSettingKey, out string focusRowName);
            _modsVersion = ModsPage.Version;
            _modsCardStateVersion = ModsPage.CardStateVersion;

            // Support both structured ModsPage.Cards and legacy ModsPage.Set(rows, status).
            IReadOnlyList<ModsPage.ModCard> incomingCards;
            IReadOnlyList<ModsPage.Row> incomingFooter;
            if (ModsPage.Cards.Count > 0 || ModsPage.FooterRows.Count > 0 || ModsPage.Rows.Count == 0)
            {
                incomingCards = ModsPage.Cards;
                incomingFooter = ModsPage.FooterRows;
            }
            else
            {
                var wrapped = new List<ModsPage.ModCard>(ModsPage.Rows.Count);
                for (int i = 0; i < ModsPage.Rows.Count; i++)
                {
                    var r = ModsPage.Rows[i];
                    wrapped.Add(new ModsPage.ModCard
                    {
                        Id = "row-" + i,
                        Name = r.Name ?? "",
                        IsEnabled = () => !string.Equals(r.Read?.Invoke(), "Off", StringComparison.OrdinalIgnoreCase),
                        IsRunning = () => string.Equals(r.Read?.Invoke(), "On", StringComparison.OrdinalIgnoreCase),
                        Error = r.Note,
                        Toggle = () => r.Change?.Invoke(1),
                    });
                }
                incomingCards = wrapped;
                incomingFooter = Array.Empty<ModsPage.Row>();
            }

            // 1. Mark removed cards as leaving (animated out when open, detached immediately when closed/initial).
            for (int i = _modCards.Count - 1; i >= 0; i--)
            {
                var existing = _modCards[i];
                if (existing.Leaving) continue;
                bool keep = false;
                for (int j = 0; j < incomingCards.Count; j++)
                    if (incomingCards[j].Id == existing.Id) { keep = true; break; }
                if (!keep)
                {
                    if (animate)
                    {
                        existing.StartDisappear(now);
                    }
                    else
                    {
                        existing.Root.RemoveFromHierarchy();
                        _modCards.RemoveAt(i);
                    }
                }
            }

            // 2. Reconcile existing & added cards in incoming order, preserving existing VisualElements in place.
            int hostCursor = 0, listCursor = 0;
            for (int j = 0; j < incomingCards.Count; j++)
            {
                var model = incomingCards[j];
                PcMenuModCard found = null;
                int foundIdx = -1;
                for (int i = 0; i < _modCards.Count; i++)
                {
                    if (!_modCards[i].Leaving && _modCards[i].Id == model.Id) { found = _modCards[i]; foundIdx = i; break; }
                }
                if (found != null)
                {
                    found.SyncFromModel(model, now, animate);
                    if (foundIdx >= 0) listCursor = Math.Max(listCursor, foundIdx + 1);
                    int idx = _modCardsHost.IndexOf(found.Root);
                    if (idx >= 0) hostCursor = Math.Max(hostCursor, idx + 1);
                }
                else
                {
                    bool wantOpen = _expandedModIds.Contains(model.Id ?? "");
                    var created = new PcMenuModCard(model, OnModCardToggle, OnModCardExpandToggle, OnModSettingStep,
                        wantOpen, animateAppear: animate, now);
                    int listAt = Math.Min(listCursor, _modCards.Count);
                    _modCards.Insert(listAt, created);
                    listCursor = listAt + 1;
                    int insertAt = Math.Min(hostCursor, _modCardsHost.childCount);
                    _modCardsHost.Insert(insertAt, created.Root);
                    hostCursor = insertAt + 1;
                }
            }

            // Keep _modCards in visual order (non-leaving cards sorted to match incoming order, leaving cards kept until detached).
            RebuildFooterRows(incomingFooter);
            RebuildModNavRows(focusCardId, focusSettingKey, focusRowName);
            _modsAnimating = AnyModCardAnimating();
        }

        private void RebuildFooterRows(IReadOnlyList<ModsPage.Row> footer)
        {
            bool same = _modsFooterRows.Count == footer.Count;
            if (same)
            {
                for (int i = 0; i < footer.Count; i++)
                    if (_modsFooterRows[i].Name != footer[i].Name) { same = false; break; }
            }
            if (same)
            {
                for (int i = 0; i < footer.Count; i++)
                {
                    _modsFooterRows[i].Read = footer[i].Read;
                    _modsFooterRows[i].Change = footer[i].Change;
                }
                return;
            }
            _modFooterHost.Clear();
            _modsFooterRows.Clear();
            for (int i = 0; i < footer.Count; i++)
            {
                var f = footer[i];
                var row = new Row { Name = f.Name, Read = f.Read, Change = f.Change, BaseEnabled = true, Enabled = true };
                var button = new Button { focusable = false, usageHints = UsageHints.DynamicColor };
                row.Element = row.Button = button;
                button.AddToClassList("pc-setting");
                button.RegisterCallback<ClickEvent>(e =>
                {
                    if (!RowAvailable(row)) return;
                    FocusRow(ModsPageIndex, row);
                    Change(row, e.localPosition.x < button.layout.width / 3 ? -1 : 1);
                    e.StopPropagation();
                });
                _modFooterHost.Add(button);
                _modsFooterRows.Add(row);
            }
        }

        private void SyncModsCardsInPlace(bool animate, double now)
        {
            _modsCardStateVersion = ModsPage.CardStateVersion;
            CaptureModsFocus(out string focusCardId, out string focusSettingKey, out string focusRowName);
            bool navChanged = false;
            for (int i = 0; i < _modCards.Count; i++)
            {
                var card = _modCards[i];
                if (card.Leaving) continue;
                if (card.SyncFromModel(card.Model, now, animate)) navChanged = true;
            }
            if (navChanged) RebuildModNavRows(focusCardId, focusSettingKey, focusRowName);
            if (_modsStatus != null) Ui.Text(_modsStatus, ModsPage.Status);
            _modsAnimating = AnyModCardAnimating();
        }

        private void RebuildModNavRows(string focusCardId, string focusSettingKey, string focusRowName)
        {
            var rows = _rows[ModsPageIndex];
            rows.Clear();
            for (int i = 0; i < _modsTopRows.Count; i++) rows.Add(_modsTopRows[i]);
            for (int i = 0; i < _modCards.Count; i++)
            {
                var card = _modCards[i];
                if (card.Leaving) continue;
                rows.Add(new Row
                {
                    Name = card.Model.Name ?? card.Id,
                    Element = card.Header,
                    ModCard = card,
                    Enabled = true,
                    BaseEnabled = true,
                    IsVisible = true,
                    Change = _ => OnModCardToggle(card),
                });
                if (card.Expanded)
                {
                    var settings = card.ActiveSettings;
                    for (int k = 0; k < settings.Count; k++)
                    {
                        var s = settings[k];
                        rows.Add(new Row
                        {
                            Name = s.Model.Label,
                            Element = s.FocusElement,
                            ModCard = card,
                            ModSetting = s,
                            Enabled = true,
                            BaseEnabled = true,
                            IsVisible = true,
                            Change = dir => OnModSettingStep(card, s, dir),
                        });
                    }
                }
            }
            for (int i = 0; i < _modsFooterRows.Count; i++) rows.Add(_modsFooterRows[i]);

            if (_page == ModsPageIndex && _inRows)
            {
                int restored = -1;
                if (focusCardId != null)
                {
                    if (focusSettingKey != null)
                    {
                        for (int i = 0; i < rows.Count; i++)
                            if (rows[i].ModCard != null && rows[i].ModCard.Id == focusCardId && rows[i].ModSetting?.Key == focusSettingKey)
                            { restored = i; break; }
                    }
                    if (restored < 0)
                    {
                        for (int i = 0; i < rows.Count; i++)
                            if (rows[i].ModCard != null && rows[i].ModCard.Id == focusCardId && rows[i].ModSetting == null)
                            { restored = i; break; }
                    }
                }
                else if (focusRowName != null)
                {
                    for (int i = 0; i < rows.Count; i++)
                        if (rows[i].ModCard == null && rows[i].Name == focusRowName)
                        { restored = i; break; }
                }
                if (restored >= 0) _row = restored;
                else _row = Math.Min(_row, Math.Max(0, rows.Count - 1));
                if (rows.Count > 0 && !RowAvailable(rows[_row])) _row = FirstEnabled(ModsPageIndex);
                Highlight();
            }
        }

        private void FocusModCardHeader(PcMenuModCard card)
        {
            var rows = _rows[ModsPageIndex];
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].ModCard == card && rows[i].ModSetting == null)
                {
                    _page = ModsPageIndex;
                    _row = i;
                    _inRows = true;
                    Highlight();
                    return;
                }
            }
        }

        private void FocusModSetting(PcMenuModCard card, PcMenuModCard.SettingEntry entry)
        {
            var rows = _rows[ModsPageIndex];
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].ModCard == card && rows[i].ModSetting == entry)
                {
                    _page = ModsPageIndex;
                    _row = i;
                    _inRows = true;
                    Highlight();
                    return;
                }
            }
        }

        private void OnModCardToggle(PcMenuModCard card)
        {
            if (card.Leaving) return;
            FocusModCardHeader(card);
            card.Model.Toggle?.Invoke();
            double now = Now();
            if (_modsVersion != ModsPage.Version)
            {
                ReconcileModsPage(animate: _open, now);
                Refresh(ModsPageIndex, true);
                return;
            }
            // Refresh card in place (checkbox tick, warning banner, badge, error, any newly appeared settings).
            if (_modsCardStateVersion != ModsPage.CardStateVersion)
            {
                SyncModsCardsInPlace(animate: _open, now);
            }
            else
            {
                card.SyncFromModel(card.Model, now, animate: _open);
                _modsAnimating = AnyModCardAnimating();
            }
            Refresh(ModsPageIndex, false);
        }

        private void OnModCardExpandToggle(PcMenuModCard card) => SetModCardExpanded(card, !card.Expanded);

        private void SetModCardExpanded(PcMenuModCard card, bool expand)
        {
            if (card.Leaving || !card.HasSettings) return;
            if (card.Expanded == expand) { FocusModCardHeader(card); return; }
            if (expand) _expandedModIds.Add(card.Id);
            else _expandedModIds.Remove(card.Id);
            double now = Now();
            card.SetExpanded(expand, now, animate: _open);
            RebuildModNavRows(card.Id, null, null);
            FocusModCardHeader(card);
            if (expand) _scrollOpeningCard = card;
            _modsAnimating = AnyModCardAnimating();
            if (_pages[ModsPageIndex].panel != null && _inRows && _row >= 0 && _row < _rows[ModsPageIndex].Count)
                _pages[ModsPageIndex].ScrollTo(_rows[ModsPageIndex][_row].Element);
        }

        private void OnModSettingStep(PcMenuModCard card, PcMenuModCard.SettingEntry entry, int dir)
        {
            if (card.Leaving || entry.Leaving) return;
            FocusModSetting(card, entry);
            entry.Model.Step?.Invoke(dir);
            card.RefreshSettingValues(force: false);
            Refresh(ModsPageIndex, false);
        }

        private bool AnyModCardAnimating()
        {
            for (int i = 0; i < _modCards.Count; i++)
                if (_modCards[i].IsAnimating || _modCards[i].Leaving) return true;
            return false;
        }

        private void TickModCards(double now)
        {
            if (!_modsAnimating) return;
            bool anyLeft = false;
            for (int i = _modCards.Count - 1; i >= 0; i--)
            {
                var card = _modCards[i];
                card.Tick(now);
                if (card.ReadyToDetach)
                {
                    card.Root.RemoveFromHierarchy();
                    _modCards.RemoveAt(i);
                }
                else if (card.IsAnimating || card.Leaving)
                {
                    anyLeft = true;
                }
            }
            if (_scrollOpeningCard != null)
            {
                if (_scrollOpeningCard.DrawerAnimatingOpen)
                {
                    if (_page == ModsPageIndex && _pages[ModsPageIndex].panel != null && _inRows && _row >= 0 && _row < _rows[ModsPageIndex].Count)
                        _pages[ModsPageIndex].ScrollTo(_rows[ModsPageIndex][_row].Element);
                }
                else
                {
                    _scrollOpeningCard = null;
                }
            }
            _modsAnimating = anyLeft;
        }

        private static readonly string[] ActionCounts = new string[33];
        /// <summary>Lane B290: "Open · 12 actions", or "None" while no mod has one.</summary>
        private static string ModActionsText()
        {
            int n = ModActions.Count;
            if (n == 0) return "None";
            if (n >= ActionCounts.Length) return "Open · " + n + " actions";
            return ActionCounts[n] ??= n == 1 ? "Open · 1 action" : "Open · " + n + " actions";
        }

        /// <summary>Lane B290: back from the Mods page, the cursor on "Mod actions".</summary>
        internal void FocusModActionsRow()
        {
            if (_modsVersion != ModsPage.Version) { ReconcileModsPage(animate: false, Now()); Refresh(ModsPageIndex, true); }
            else if (_modsCardStateVersion != ModsPage.CardStateVersion) { SyncModsCardsInPlace(animate: false, Now()); Refresh(ModsPageIndex, false); }
            if (_page != ModsPageIndex) SetCategory(ModsPageIndex);
            if (_modActionsRow != null) FocusRow(ModsPageIndex, _modActionsRow);
        }

        private string ModsSwitchText()
        {
            bool on = UserSettings.ModsForRun(_prefs.Mods, GameSettings.Arg, GameSettings.Flag, UserSettings.Automated);
            if (on == _prefs.Mods) return on ? "On" : "Off";
            return on ? "On (this run)" : "Off (this run)";
        }

        /// <summary>The status line and each mod card's live state, updated in place without allocating when unchanged.</summary>
        private void RefreshModNotes()
        {
            if (_modsStatus != null) Ui.Text(_modsStatus, ModsPage.Status);
            double now = Now();
            for (int i = 0; i < _modCards.Count; i++)
            {
                if (_modCards[i].Leaving) continue;
                _modCards[i].RefreshLiveState(now, animate: _open);
            }
            if (AnyModCardAnimating()) _modsAnimating = true;
        }

        /// <summary>Per frame: a settled save, the Resolution and Window mode rows when the window changes, and glow off when it is off (the cursor is <see cref="Ui"/>'s).</summary>
        private int _shownW = int.MinValue, _shownH;
        private FullScreenMode _shownMode = (FullScreenMode)(-1);
        internal void Tick(bool open, double now)
        {
            _lastTickNow = now;
            // Only when the window size, mode or the command-line hold changed: an idle open frame must not allocate.
            bool holdEnded = _rows[DisplayPage].Count > 0 && !CommandLineOwnsSize && _rows[DisplayPage][0].Override != null;
            bool moved = Sizes.Live && (Sizes.LiveWidth != _shownW || Sizes.LiveHeight != _shownH);
            bool modeChanged = Screen.fullScreenMode != _shownMode;
            if (holdEnded) _rows[DisplayPage][0].Override = null;
            if (moved) { _shownW = Sizes.LiveWidth; _shownH = Sizes.LiveHeight; }
            if (modeChanged) _shownMode = Screen.fullScreenMode;
            if (open && (holdEnded || moved || modeChanged)) Refresh(DisplayPage, false);
            if (open)
            {
                if (_modsVersion != ModsPage.Version) { ReconcileModsPage(animate: true, now); Refresh(ModsPageIndex, true); }
                else if (_modsCardStateVersion != ModsPage.CardStateVersion) { SyncModsCardsInPlace(animate: true, now); Refresh(ModsPageIndex, false); }
                if (_modsAnimating) TickModCards(now);
            }
            if (open) RefreshModKeys(); // lane B91
            if (open) _scale?.Tick(PointerHeld(), now); // lane B273, B280
            else _scale?.Release(); // lane B280: a menu closed mid-drag keeps the stop it was on
            if (open) _subtitleScale?.Tick(); // lane B282
            if (_dirtySave && now >= _saveAt) FlushSave();
            if (!_prefs.Glow) Shader.SetGlobalVector(Glow, Vector4.zero);
        }

        /// <summary>Lane B280: a press is still down on the mouse's left button, a touch or a pen, so a scale drag from
        /// any of them ends on its own release (the Tick release is for a release the slider never saw).</summary>
        private static bool PointerHeld()
        {
            if (UnityEngine.InputSystem.Mouse.current is { } mouse && mouse.leftButton.isPressed) return true;
            if (UnityEngine.InputSystem.Touchscreen.current is { } touch && touch.primaryTouch.press.isPressed)
                return true;
            return UnityEngine.InputSystem.Pen.current is { } pen && pen.tip.isPressed;
        }

        /// <summary>Applies the levels at game start, once (later changes apply from the menu).</summary>
        internal static void ApplyStartedGame(FfxGame game)
        {
            _gameVolumes = -1;
            ApplyAudio(UserSettings.Effective());
            game?.SetMessageSkip(MessageSkip.Active);
            game?.SetApShare(ApShare.Active);
            game?.SetAlwaysSensor(AlwaysSensor.Active);
            game?.SetBlitzAutoTechCopy(Blitz.BlitzAutoTechCopy.Active);
        }
    }

    /// <summary>Watches the window every frame, including a run with no game, handles F11 fullscreen toggle, and saves a settled hand resize.</summary>
    internal sealed class WindowSizeKeeper : MonoBehaviour
    {
        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (FfxuKeys.FullscreenKeyReady(GameHost.Instance, UnityEngine.InputSystem.Keyboard.current))
                OptionsPanel.ToggleFullscreen();
            OptionsPanel.FinishRequestedWindow(now);
            OptionsPanel.ObserveWindow(Screen.width, Screen.height,
                Screen.fullScreenMode == FullScreenMode.Windowed, now);
        }
    }
}
