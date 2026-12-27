using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using FFXU.Modding.Net;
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
        private static readonly string[] OffOnLabels = { "Off", "On" };
        private static readonly string[] BackgroundLabels = { "Save power", "Full speed" };
        private static readonly string[] UnfocusedFpsLabels = { "15 fps", "30 fps", "60 fps", "90 fps", "Unlimited" };
        private static readonly string[] LookLabels = { "Remastered", "Classic" };
        private static readonly string[] PyreflyLabels = { "Smoke", "Classic" };
        private static readonly string[] Quality3Labels = { "Off", "Low", "High" };
        private static readonly string[] UnderwaterLabels = { "Clear", "Atmospheric", "Off (the game's)" };
        private static readonly string[] FallingWaterLabels = { "Classic", "Remastered" };
        private static readonly string[] WaterLabels = { "Classic", "Clear", "Clear with reflections" };
        private static readonly string[] OutfitLabels = { "FFX", "FFX-2" };
        private static readonly string[] AaNoMsaaLabels = { "Off", "FXAA", "SMAA" };
        private static readonly string[] BusSpeedLabels = { "Normal", "Game speed" };
        private static readonly string[] EscMusicLabels = { "Keeps playing", "Pauses" };
        private static readonly string[] SoundtrackLabels = { "Arranged", "Original" };
        private static readonly string[] RagdollLabels = { "Classic", "Ragdoll" };
        private static readonly string[] SensorLabels = { "Off", "Always on" };
        private static readonly string[] PickupsLabels = { "Classic message", "Toast" };
        private static readonly string[] MessageSkipLabels = { "Classic", "Fast (1/10)" };
        private static readonly string[] CloisterLabels = { "Off", "Ask" };
        private static readonly string[] TutorialLabels = { "Show", "Skip" };
        private static readonly string[] LightningLabels = { "Player's speed", "Speed x1" };
        private static readonly string[] SaveAnywhereLabels = { "Off · pure run", "On" };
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
        private readonly List<PcMenuChoiceRow> _choiceRows = new();
        private bool _choicesAnimating;
        private PcMenuScaleRow _scale; // lane B273
        private PcMenuSubtitleScaleRow _subtitleScale; // lane B282
        private PcMenuTextRow _relay; // the multiplayer relay's address
        // lane B517 (soundtrack-toggle): the save's soundtrack and its pending frame-boundary switch
        private SoundtrackToggle.State _soundtrackState = SoundtrackToggle.State.Unavailable("the game is not running");
        private string _soundtrackDescription = SoundtrackToggle.Describe(SoundtrackToggle.State.Unavailable("the game is not running"));
        private long _soundtrackTicket;
        private bool _soundtrackPending; // lane B517: a step made while a switch was running, applied when it answers
        private int _soundtrackPendingIndex;
        private PcMenuChoiceRow _speed; // lane B318: the Game speed buttons
        private PcMenuChoiceRow _repeatSpeed; // lane B359: Settings › Controls › Menu repeat speed buttons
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
        /// <summary>Lane B356: raised when "Music in the Esc menu" changes so an open Esc menu updates its audio hold live.</summary>
        internal Action EscMusicChanged;
        /// <summary>Lane B443: raised when the Game page's speed row applies a speed to a running game (the Esc menu
        /// sets it to <see cref="PauseView.NoteHandPickedSpeed"/>).</summary>
        internal Action HandPickedSpeed;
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
            internal PcMenuChoiceRow Choice; // lane B318 / B357: the button row (a button per choice)
            internal PcMenuTextRow Entry; // a row whose value is typed
            internal Func<string> StatusText; // lane B357: disabled/override reason shown as note & returned by TryRowTextForTest
            internal Func<string> DescriptionWhen; // lane B517: live description text (updated in Refresh)
            internal PcMenuModCard ModCard; // lane B357: a Settings › Mods card (header or inner setting)
            internal PcMenuModCard.SettingEntry ModSetting; // lane B357: non-null for an inner setting row
            internal string Name, Value, Text, Override, Description;
            internal Label DescriptionLabel; // lane B397: optional wrapped description line drawn under the row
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
            // Through DisplayServer (lane B566): in an editor with no display server these calls crash Unity, so none
            // is made there; the monitor list then stays empty and the sizes below fall back to the window's.
            ReadDisplayLayout(_monitors);
            foreach (var r in DisplayServer.Resolutions)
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
            }, commandLine: runDisplay.SizeFromCommandLine,
                description: "The window's size in Windowed mode. Current keeps the size it opens at; a hand resize is saved.");
            ChoiceRow(0, "Window mode", ModeNames, () =>
            {
                int m = RunDisplay.ModeFromCommandLine ? RunDisplay.WindowMode : _prefs.WindowMode;
                if (m >= 0 && m < Modes.Length) return m;
                var liveMode = DisplayServer.WindowMode;
                var live = liveMode == FullScreenMode.MaximizedWindow ? FullScreenMode.Windowed : liveMode;
                int idx = Array.IndexOf(Modes, live);
                return idx >= 0 ? idx : 0;
            }, i =>
            {
                if (RunDisplay.ModeFromCommandLine) return;
                _prefs.WindowMode = i; ApplyWindow(_prefs);
            }, commandLine: runDisplay.ModeFromCommandLine,
                description: "Borderless, Windowed or Fullscreen (exclusive needs Windows). F11 switches Windowed and Borderless.");
            Choice(0, "Monitor", () => runDisplay.MonitorFromCommandLine
                ? (runDisplay.Monitor >= 0 && runDisplay.Monitor < _monitors.Count ? _monitors[runDisplay.Monitor].name : "Current")
                : _prefs.Monitor >= 0 && _prefs.Monitor < _monitors.Count ? _monitors[_prefs.Monitor].name : "Current", d =>
            {
                if (runDisplay.MonitorFromCommandLine || _monitors.Count == 0) return;
                _prefs.Monitor = Cycle(_prefs.Monitor, d, _monitors.Count); MoveWindow(_prefs.Monitor);
            }, commandLine: runDisplay.MonitorFromCommandLine, description: "The monitor the game window is placed on.");
            ChoiceRow(0, "VSync", OffOnLabels, () => _prefs.VSync ? 1 : 0, i => { _prefs.VSync = i != 0; ApplyFrameLimit(Run()); }, overrideArg: "vsync",
                description: "Waits for the monitor's refresh before showing a frame, which avoids screen tearing.");
            Choice(0, "Frame limit", () => _prefs.FrameLimit < 0 ? "Unlimited" : $"{_prefs.FrameLimit} fps", d =>
            { var caps = UserSettings.FrameLimits; _prefs.FrameLimit = caps[Cycle(Array.IndexOf(caps, _prefs.FrameLimit), d, caps.Length)]; ApplyFrameLimit(Run()); }, "frame-limit",
                description: "The frame rate cap while the window is in front. Behind other windows, Save power caps it lower.");
            // lane B61 (background-power): minimized or behind another window, Save power paces Unity's frame down (read live)
            ChoiceRow(0, "In the background", BackgroundLabels, () => BackgroundPower.FullSpeed ? 1 : 0,
                i => { if (BackgroundPower.CommandLineFullSpeed != null) return; _prefs.BackgroundFullSpeed = i != 0; },
                commandLine: BackgroundPower.CommandLineFullSpeed != null,
                description: "Save power lowers FFXU's frame rate when minimized or behind another window; the game keeps running.");
            // lane B81 (min-pause): pause game and sound while minimized, and configurable unfocused frame limit (read live)
            bool pauseMinimizedPinned = BackgroundPower.CommandLinePauseMinimized != null;
            ChoiceRow(DisplayPage, "Pause while minimized", OffOnLabels, () => BackgroundPower.PauseWhileMinimized ? 1 : 0,
                i => { if (BackgroundPower.CommandLinePauseMinimized != null) return; _prefs.PauseWhileMinimized = i != 0; },
                commandLine: pauseMinimizedPinned);
            SettingNote(DisplayPage, "Pauses the game and its sound while minimized. Unfocused visible windows keep running.");
            bool unfocusedFpsPinned = BackgroundPower.CommandLineUnfocusedFps != null;
            ChoiceRow(DisplayPage, "Frame limit when unfocused", UnfocusedFpsLabels, () => UnfocusedCapIndex(BackgroundPower.UnfocusedFps),
                i =>
                {
                    if (BackgroundPower.CommandLineUnfocusedFps != null || BackgroundPower.FullSpeed) return;
                    _prefs.UnfocusedFrameLimit = UserSettings.UnfocusedFrameLimits[i];
                },
                commandLine: unfocusedFpsPinned,
                enabledWhen: unfocusedFpsPinned ? null : () => !BackgroundPower.FullSpeed,
                statusText: () => BackgroundPower.UnfocusedFps > 0 && Array.IndexOf(UserSettings.UnfocusedFrameLimits, BackgroundPower.UnfocusedFps) < 0
                    ? BackgroundPolicy.UnfocusedLabel(BackgroundPower.UnfocusedFps) : null);
            SettingNote(DisplayPage, "Caps the frame rate while behind another window under Save power; never above Frame limit.");
            // lane B11 (viewport): how wide a cutscene is drawn on a wider window; past it the strips are dimmed and soft
            ChoiceRow(0, "Cutscene width", Viewport.CutsceneWidthNames, () => Mathf.Clamp(Run().CutsceneWidth, 0, 2), i =>
            { _prefs.CutsceneWidth = i; ApplyGraphics(Run()); }, overrideArg: "cutscene-width",
                description: "In cutscenes on a wider window, the side strips past this width are dimmed and blurred, not cut off.");
            // lane B84 (battle-hud): how wide the UI lays out on landscape widescreen (live on change; portrait/below 4:3 stay B11)
            bool uiLayoutPinned = SafeArea.ParseLayout(GameSettings.Arg("ui-layout") ?? GameSettings.Arg("ui-width")) != null;
            ChoiceRow(0, "UI layout", SafeArea.LayoutNames, () => Mathf.Clamp(Run().UiLayout, 0, SafeArea.LayoutNames.Length - 1), i =>
            { if (uiLayoutPinned) return; _prefs.UiLayout = i; ApplyGraphics(Run()); },
                split: 2, commandLine: uiLayoutPinned,
                description: "How wide the interface spreads on an ultrawide window: to its corners, or inside a centred 16:9 box.");
            // lane B67 (live-look): the whole game's look, as F7; the frame after a step is already the other look
            ChoiceRow(GraphicsPage, "Look", LookLabels, () => Looks.LiveLook.Classic ? 1 : 0, i =>
            { if ((i == 1) != Looks.LiveLook.Classic) Looks.LiveLook.Toggle("Settings"); },
                commandLine: Looks.LiveLook.Pinned,
                description: "The whole picture: FFXU's Remastered look, or the original game's (Classic). F7 switches it too.");
            // Below 100%: uses the active upscaler when Apply to == Movies and the game, otherwise plain bilinear stretch.
            Choice(1, "Render scale", RenderScaleText, d =>
            { _prefs.RenderScale = Mathf.Clamp(Mathf.Round((_prefs.RenderScale + d * 0.05f) * 20) / 20, 0.5f, 1); ApplyGraphics(Run()); }, "render-scale",
                description: "The resolution the game renders at; below 100% it is stretched or upscaled to fill the window.");
            ChoiceRow(1, "Glow", OffOnLabels, () => _prefs.Glow ? 1 : 0, i => { _prefs.Glow = i != 0; RestoreGlow(); },
                description: "The game's own glow effect, which makes bright parts of the picture bloom.");
            // lane R1b / B75: read every frame by the effects; greyed and unchangeable while Classic is on
            ChoiceRow(GraphicsPage, "Pyreflies", PyreflyLabels, () => Looks.LiveLook.Classic ? 1 : (Effects.Remaster.PyreflyLook.Smoke(_prefs) ? 0 : 1),
                i => { if (Looks.LiveLook.Classic) return; _prefs.ClassicPyreflies = i != 0; },
                overrideArg: "pyreflies", enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Effects.Remaster.PyreflyLook.Label(_prefs) : null,
                description: "What a fiend's death releases: FFXU's smoke-like pyreflies, or the game's own. Only in Remastered.");
            // lane R6 / B75: read every frame by the foliage runtime; greyed and unchangeable while Classic is on
            ChoiceRow(GraphicsPage, "Foliage", Quality3Labels, () => Looks.LiveLook.Classic ? 0 : Mathf.Clamp((int)(Looks.Foliage.FoliageRuntime.Forced ?? _prefs.Foliage), 0, 2),
                i => { if (Looks.LiveLook.Classic) return; _prefs.Foliage = (Looks.Foliage.FoliageQuality)i; },
                overrideArg: "foliage", enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.Foliage.FoliageRuntime.Label(_prefs) : null,
                description: "Wind in the plants, light through the leaves and generated grass; Low has less. Only in Remastered.");
            // lane R12 (kilika-woods): live-switchable hanging/climbing vines and path relief + joint plants (Remastered only)
            ChoiceRow(GraphicsPage, "Vines", OffOnLabels, () => Looks.LiveLook.Classic ? 0 : ((Looks.Foliage.FoliageRuntime.ForcedVines ?? _prefs.Vines) ? 1 : 0),
                i => { if (Looks.LiveLook.Classic || Looks.Foliage.FoliageRuntime.ForcedVines.HasValue) return; _prefs.Vines = i != 0; },
                overrideArg: "vines", enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.Foliage.FoliageRuntime.VinesLabel(_prefs) : null,
                description: "Generated hanging and climbing vines in wooded rooms. Only in Remastered.");
            ChoiceRow(GraphicsPage, "Path detail", OffOnLabels, () => Looks.LiveLook.Classic ? 0 : ((Looks.Foliage.FoliageRuntime.ForcedPathDetail ?? _prefs.PathDetail) ? 1 : 0),
                i => { if (Looks.LiveLook.Classic || Looks.Foliage.FoliageRuntime.ForcedPathDetail.HasValue) return; _prefs.PathDetail = i != 0; },
                overrideArg: "path-detail", enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.Foliage.FoliageRuntime.PathDetailLabel(_prefs) : null,
                description: "Adds relief and small plants between the stones to the game's paved paths. Only in Remastered.");
            // lane R7 / B75: real-time shadows (Remastered); applied at once, greyed and unchangeable while Classic is on
            ChoiceRow(GraphicsPage, "Shadows", Quality3Labels, () => Looks.LiveLook.Classic ? 0 : Mathf.Clamp((_run ?? Run()).Shadows, 0, 2), i =>
            { if (Looks.LiveLook.Classic) return; _prefs.Shadows = i; ApplyGraphics(Run()); },
                overrideArg: "shadows", enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.ShadowSettings.Label((_run ?? Run()).Shadows, true, false) : null,
                description: "Real-time shadows of characters, fiends and props. High is sharper and costs more. Remastered only.");
            // lane B124 (ssao-normals): screen-space ambient occlusion (Remastered only); greyed and off while Classic is on
            bool aoCommandLine = Looks.AmbientOcclusion.AmbientOcclusionSettings.CommandLineOverride().HasValue;
            ChoiceRow(GraphicsPage, "Ambient occlusion", OffOnLabels,
                () => Looks.LiveLook.Classic ? 0 : ((_run ?? Run()).AmbientOcclusion ? 1 : 0),
                i =>
                {
                    if (Looks.LiveLook.Classic || aoCommandLine) return;
                    _prefs.AmbientOcclusion = i != 0;
                    ApplyGraphics(Run());
                }, commandLine: aoCommandLine, enabled: !Looks.LiveLook.ClassicOnly, enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.AmbientOcclusion.AmbientOcclusionSettings.Label((_run ?? Run()).AmbientOcclusion, true, aoCommandLine) : null);
            SettingNote(GraphicsPage, Looks.AmbientOcclusion.AmbientOcclusionSettings.CostNote);
            // lane R8 / B75 / B93: read every frame by the underwater look (Clear, Atmospheric, Off: the game's);
            // greyed and unchangeable while Classic is on
            ChoiceRow(GraphicsPage, "Underwater", UnderwaterLabels,
                () => UnderwaterIndex(Looks.LiveLook.Classic ? Looks.Underwater.UnderwaterLook.Off : (Looks.Underwater.UnderwaterRuntime.Forced ?? _prefs.Underwater)),
                i => { if (Looks.LiveLook.Classic) return; _prefs.Underwater = UnderwaterByIndex(i); },
                overrideArg: "underwater", enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.Underwater.UnderwaterRuntime.Label(_prefs) : null,
                description: "The picture under water: FFXU's clear or moody overlay, or the game's own (Off). Only in Remastered.");
            // lane R10 / B75: read every frame by the falling-water look; greyed and unchangeable while Classic is on
            ChoiceRow(GraphicsPage, "Falling water", FallingWaterLabels,
                () => Looks.LiveLook.Classic ? 0 : ((Looks.FallingWater.FallingWaterRuntime.Forced ?? _prefs.FallingWater) == Looks.FallingWater.FallingWaterLook.Remastered ? 1 : 0),
                i =>
                {
                    if (Looks.LiveLook.Classic) return;
                    _prefs.FallingWater = i != 0 ? Looks.FallingWater.FallingWaterLook.Remastered : Looks.FallingWater.FallingWaterLook.Classic;
                }, overrideArg: "falling-water", enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.FallingWater.FallingWaterRuntime.Label(_prefs) : null,
                description: "Remastered draws waterfalls smoothly; Classic as the game does, in steps that show most above 1×.");
            // lane R11: the water (read every frame by Looks.Water.WaterRuntime); greyed and unchangeable while Classic is on
            ChoiceRow(GraphicsPage, "Water", WaterLabels,
                () => Looks.LiveLook.Classic ? 0 : Mathf.Clamp((int)(Looks.Water.WaterRuntime.Forced ?? _prefs.Water), 0, 2),
                i =>
                {
                    if (Looks.LiveLook.Classic || Looks.Water.WaterRuntime.Forced.HasValue) return;
                    _prefs.Water = (Looks.Water.WaterLook)i;
                }, overrideArg: "water", enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.Water.WaterRuntime.Label(_prefs) : null,
                description: "The game's water: as it was, clear by depth, or clear with real reflections. Remastered only.");
            // lane B127: no "Reflection quality" row; Low (a quarter-size mirror) cost no less than High on x-left (the
            // second camera's own work dominates), so the one choice left is the Water row's reflections on or off
            // lane B116 (hands-smooth): load-time hand subdivision (Remastered default On, live-switchable)
            // and experimental cutscene models in field rooms only (default Off, battle always normal).
            bool smoothHandsPinned = Looks.ModelDetail.ModelDetailSettings.SmoothHandsCommandLine;
            ChoiceRow(GraphicsPage, "Smooth hands", OffOnLabels,
                () => Looks.LiveLook.Classic ? 0 : (Looks.ModelDetail.ModelDetailSettings.SmoothHandsLabel(_prefs).StartsWith("On", StringComparison.Ordinal) ? 1 : 0),
                i =>
                {
                    if (Looks.LiveLook.Classic || smoothHandsPinned) return;
                    _prefs.SmoothHands = i != 0;
                    Looks.ModelDetail.ModelDetailSettings.NotifyChanged();
                }, commandLine: smoothHandsPinned, enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.ModelDetail.ModelDetailSettings.SmoothHandsLabel(_prefs) : null,
                description: "Smooths characters' hands and fingers by subdividing their meshes. Only in Remastered.");
            bool highDetailPinned = Looks.ModelDetail.ModelDetailSettings.HighDetailCommandLine;
            ChoiceRow(GraphicsPage, "High-detail field models", OffOnLabels,
                () => Looks.LiveLook.Classic ? 0 : (Looks.ModelDetail.ModelDetailSettings.HighDetailFieldLabel(_prefs).StartsWith("On", StringComparison.Ordinal) ? 1 : 0),
                i =>
                {
                    if (Looks.LiveLook.Classic || highDetailPinned) return;
                    _prefs.HighDetailFieldModels = i != 0;
                    Looks.ModelDetail.ModelDetailSettings.NotifyChanged();
                }, commandLine: highDetailPinned, enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? Looks.ModelDetail.ModelDetailSettings.HighDetailFieldLabel(_prefs) : null);
            SettingNote(GraphicsPage, "Uses cutscene party models in field rooms (battle keeps normal models). Cloth is static (sleeves/skirts stay rigid) and Kimahri's fingers stay in rest pose.");
            // lane B302 (x2-models): Settings > Graphics > Character models (Yuna / Rikku FFX vs FFX-2 default outfits, both looks).
            SectionHeader(GraphicsPage, "Character models");
            // lane B439: three-way (FFX / FFX-2 / Wedding dress); only the FFX-2 button needs FFX2_Data.vbf.
            bool x2YunaPinned = Looks.ModelDetail.ModelDetailSettings.YunaOutfitCommandLine;
            var yunaRow = ChoiceRow(GraphicsPage, "Yuna", Looks.ModelDetail.ModelDetailSettings.YunaOutfitLabels,
                () => Looks.ModelDetail.ModelDetailSettings.YunaOutfitIndex(_prefs),
                i =>
                {
                    if (x2YunaPinned || !Looks.ModelDetail.ModelDetailSettings.YunaOutfitChoiceAvailable(i)) return;
                    _prefs.YunaModel = Looks.ModelDetail.ModelDetailSettings.YunaOutfitForIndex(i);
                    Looks.ModelDetail.ModelDetailSettings.NotifyChanged();
                }, commandLine: x2YunaPinned,
                statusText: () => Looks.ModelDetail.ModelDetailSettings.YunaOutfitNote(_prefs),
                description: "Yuna's model in the field, in battle and in menus: FFX, FFX-2 Gunner (needs the FFX-2 data) "
                    + "or her wedding dress.");
            yunaRow.ChoiceAvailable = Looks.ModelDetail.ModelDetailSettings.YunaOutfitChoiceAvailable;
            bool x2RikkuPinned = Looks.ModelDetail.ModelDetailSettings.RikkuOutfitCommandLine;
            ChoiceRow(GraphicsPage, "Rikku", OutfitLabels,
                () => Looks.ModelDetail.ModelDetailSettings.RikkuOutfitLabel(_prefs) == "FFX-2" ? 1 : 0,
                i =>
                {
                    if (!Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable || x2RikkuPinned) return;
                    _prefs.RikkuModel = i != 0 ? Looks.ModelDetail.ModelDetailSettings.OutfitX2RikkuThief : Looks.ModelDetail.ModelDetailSettings.OutfitFfx;
                    Looks.ModelDetail.ModelDetailSettings.NotifyChanged();
                }, commandLine: x2RikkuPinned && Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable,
                enabledWhen: () => Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable,
                statusText: () => !Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable ? Looks.ModelDetail.ModelDetailSettings.MissingX2DataLabel : null,
                description: "Rikku's model in the field, in battle and in menus: her FFX outfit or her FFX-2 Thief outfit.");
            SettingNote(GraphicsPage, "Uses Yuna (Gunner) and Rikku (Thief) from FFX2_Data.vbf, or Yuna's wedding dress, in both Remastered and Classic looks. Story-specific FFX outfits keep their FFX model.");
            Choice(1, "Brightness", () => Mathf.RoundToInt(_prefs.Brightness * 100) + "%", d =>
            { _prefs.Brightness = Mathf.Clamp(Mathf.Round((_prefs.Brightness + d * 0.05f) * 20) / 20, 0.5f, 1.5f); _brightness = _prefs.Brightness; },
                description: "Brightens or darkens the whole picture, from 50% to 150%.");
            // lane B63 / B75 (anti-aliasing): Remastered only; "Off (Classic look)", greyed and unchangeable while Classic is on
            bool aaCommandLine = Looks.AntiAliasing.AntiAliasingSettings.TryParse(GameSettings.Arg("aa"), out _);
            bool aaMsaa = Looks.AntiAliasing.AntiAliasingSettings.MsaaSupported;
            ChoiceRow(GraphicsPage, "Anti-aliasing", aaMsaa ? Looks.AntiAliasing.AntiAliasingSettings.ModeNames : AaNoMsaaLabels,
                () => Looks.LiveLook.Classic ? 0 : (int)Looks.AntiAliasing.AntiAliasingSettings.ResolveForDevice(
                    (Looks.AntiAliasing.AntiAliasingMode)Looks.AntiAliasing.AntiAliasingSettings.Clamp((_run ?? Run()).AntiAliasing), aaMsaa),
                i =>
                {
                    if (Looks.LiveLook.Classic || aaCommandLine) return;
                    _prefs.AntiAliasing = i;
                    ApplyGraphics(Run());
                }, commandLine: aaCommandLine, enabled: !Looks.LiveLook.ClassicOnly, enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => AntiAliasingStatusNote((_run ?? Run()).AntiAliasing, Looks.LiveLook.Classic, aaMsaa),
                description: "Smooths the jagged edges of the 3D picture, never of text or movies. Only in Remastered.");
            // lane B45 (upscalers): Settings > Graphics > Upscalers section
            SectionHeader(GraphicsPage, "Upscalers");
            ChoiceRow(GraphicsPage, "Upscaler", Looks.Upscale.UpscaleSettings.UpscalerNames,
                () => Mathf.Clamp((int)Run().Upscale.Kind, 0, Looks.Upscale.UpscaleSettings.UpscalerNames.Length - 1),
                i =>
                {
                    _prefs.Upscale.Kind = (Looks.Upscale.UpscalerKind)i;
                    ApplyGraphics(Run());
                }, split: 3, overrideArg: "upscaler",
                description: "How a movie, or the game under 100% Render scale, is fitted to the window (see Apply to).");
            Choice(GraphicsPage, "Sharpness", () => Mathf.RoundToInt(Run().Upscale.Sharpness * 100) + "%", d =>
            {
                _prefs.Upscale.Sharpness = Mathf.Clamp01(Mathf.Round((_prefs.Upscale.Sharpness + d * 0.05f) * 20f) / 20f);
                ApplyGraphics(Run());
            }, "upscaler-sharpness", visible: () => Looks.Upscale.UpscaleSettings.UsesSharpness(Run().Upscale.Kind),
                description: "Edge sharpening of AMD FSR 1 and NVIDIA NIS.");
            ChoiceRow(GraphicsPage, "Anime4K quality", Looks.Upscale.UpscaleSettings.Anime4kVariantNames,
                () => Mathf.Clamp((int)Run().Upscale.Anime4kQuality, 0, Looks.Upscale.UpscaleSettings.Anime4kVariantNames.Length - 1),
                i =>
                {
                    _prefs.Upscale.Anime4kQuality = (Looks.Upscale.Anime4kVariant)i;
                    ApplyGraphics(Run());
                }, overrideArg: "upscaler-variant", visible: () => Looks.Upscale.UpscaleSettings.UsesAnime4kVariant(Run().Upscale.Kind),
                description: "Which Anime4K network is used: Fast is the lighter one, Quality the heavier.");
            ChoiceRow(GraphicsPage, "Apply to", Looks.Upscale.UpscaleSettings.ScopeNames,
                () => Mathf.Clamp((int)Run().Upscale.Scope, 0, Looks.Upscale.UpscaleSettings.ScopeNames.Length - 1),
                i =>
                {
                    _prefs.Upscale.Scope = (Looks.Upscale.UpscaleScope)i;
                    ApplyGraphics(Run());
                }, commandLine: GameSettings.Flag("upscale-game") || GameSettings.Arg("upscale-game") != null,
                description: "Where the upscaler is used: movies only, or the game as well when Render scale is below 100%.");
            // lane B60 (skip-fmv): "Skip FMV" button in the lower left while a movie plays (after the mouse moves)
            SectionHeader(GraphicsPage, "Movies");
            ChoiceRow(GraphicsPage, "Skip FMV button", OffOnLabels, () => SkipFmvEffective() ? 1 : 0,
                i => { if (SkipFmvOverridden) return; _prefs.SkipFmvButton = i != 0; },
                commandLine: SkipFmvOverridden,
                description: "Shows a Skip FMV button in the lower left while a movie plays, once the mouse moves.");
            // lane B344 (cutscene-skip-fast): "Skip cutscene" button over in-engine cutscenes (after 4 s, while the mouse moves)
            ChoiceRow(GraphicsPage, "Skip cutscene button", OffOnLabels, () => SkipCutsceneEffective() ? 1 : 0,
                i => { if (SkipCutsceneOverridden) return; _prefs.SkipCutsceneButton = i != 0; },
                commandLine: SkipCutsceneOverridden,
                description: "Shows a Skip cutscene button over in-engine cutscenes after 4 s, while the mouse moves.");
            // lane B119 (movie-fsr3): live AMD FSR 3 30 -> 60 fps movie frame generation (default On, Remastered only)
            bool movieFgCli = Looks.FrameGen.MovieFrameGenRuntime.CliOverride.HasValue;
            ChoiceRow(GraphicsPage, "60 fps movies", OffOnLabels,
                () => (Looks.LiveLook.Classic || !Looks.FrameGen.MovieFrameGenResources.HasComputeSupport) ? 0
                    : (Looks.FrameGen.MovieFrameGenRuntime.Label(_prefs, true).StartsWith("On", StringComparison.Ordinal) ? 1 : 0),
                i =>
                {
                    if (Looks.LiveLook.Classic || movieFgCli || !Looks.FrameGen.MovieFrameGenResources.HasComputeSupport) return;
                    _prefs.MovieFrameGen = i != 0;
                    Looks.FrameGen.MovieFrameGenRuntime.Apply(Run().MovieFrameGen);
                }, commandLine: movieFgCli,
                enabledWhen: () => !Looks.LiveLook.Classic && Looks.FrameGen.MovieFrameGenResources.HasComputeSupport,
                statusText: () => (Looks.LiveLook.Classic || !Looks.FrameGen.MovieFrameGenResources.HasComputeSupport)
                    ? Looks.FrameGen.MovieFrameGenRuntime.Label(_prefs, Looks.FrameGen.MovieFrameGenResources.HasComputeSupport) : null,
                description: "Generates in-between frames so the 30 fps movies play at 60. Remastered only, at 1× speed.");
            Audio("Master", () => _prefs.Master, () => _prefs.MuteMaster, (v, m) => { _prefs.Master = v; _prefs.MuteMaster = m; }, "master-volume",
                description: "Scales every other volume. Its speaker button mutes all sound.");
            Audio("Music", () => _prefs.Music, () => _prefs.MuteMusic, (v, m) => { _prefs.Music = v; _prefs.MuteMusic = m; });
            Audio("Sound effects", () => _prefs.Effects, () => _prefs.MuteEffects, (v, m) => { _prefs.Effects = v; _prefs.MuteEffects = m; });
            Audio("Voice", () => _prefs.Voice, () => _prefs.MuteVoice, (v, m) => { _prefs.Voice = v; _prefs.MuteVoice = m; });
            Audio("Movies", () => _prefs.Movies, () => _prefs.MuteMovies, (v, m) => { _prefs.Movies = v; _prefs.MuteMovies = m; },
                description: "The soundtrack of a replacement movie from a pack or mod. The game's own movies ignore it.");
            Audio("Background volume", () => _prefs.Background, () => _prefs.MuteBackground, (v, m) => { _prefs.Background = v; _prefs.MuteBackground = m; },
                description: "How loud everything is while another window is in front of the game.");
            // lane B24 (audio-buses): music and ambience in real time (Normal) or at the game's speed; live
            ChoiceRow(AudioPage, "Music speed", BusSpeedLabels, () => (_run ?? Run()).MusicAtGameSpeed ? 1 : 0,
                i => { _prefs.MusicAtGameSpeed = i != 0; ApplyBusSpeeds(Run()); }, overrideArg: "music-speed",
                description: "Normal plays music in real time at every game speed; Game speed stretches it along with the game.");
            ChoiceRow(AudioPage, "Ambience speed", BusSpeedLabels, () => (_run ?? Run()).AmbienceAtGameSpeed ? 1 : 0,
                i => { _prefs.AmbienceAtGameSpeed = i != 0; ApplyBusSpeeds(Run()); }, overrideArg: "ambience-speed",
                description: "Normal plays the room's ambience in real time at every game speed; Game speed follows the game.");
            // lane B356 (esc-music): music and ambience keep playing in the Esc menu by default; live
            ChoiceRow(AudioPage, "Music in the Esc menu", EscMusicLabels, () => EscMusicPausedEffective() ? 1 : 0,
                i =>
                {
                    if (EscMusicOverridden) return;
                    bool pause = i != 0;
                    if (_prefs.PauseMusicInEscMenu == pause) return;
                    _prefs.PauseMusicInEscMenu = pause;
                    if (_run != null) _run.PauseMusicInEscMenu = pause; // lane B517: keep the cached run settings the row reads in step
                    EscMusicChanged?.Invoke();
                }, commandLine: EscMusicOverridden,
                statusText: () => EscMusicOverridden ? EscMusicText(EscMusicPausedEffective(), true) : null);
            // lane B517 (soundtrack-toggle): the save's soundtrack (0 Arranged, 1 Original), read on open; switches the music now
            ChoiceRow(AudioPage, "Soundtrack", SoundtrackLabels, () => _soundtrackState.Value,
                i => ChangeSoundtrack(i),
                enabledWhen: () => _soundtrackState.Available,
                descriptionWhen: () => _soundtrackDescription,
                description: SoundtrackToggle.AvailableText);
            Ui.Label(_pages[AudioPage], "ui-copy", "At a game speed above 1×, Normal keeps the music and the room's ambience at their own tempo and pitch. "
                + "Voices and sound effects always follow the game. A movie's soundtrack has its music mixed in, so it plays at the movie's speed. "
                + "Keeps playing leaves background music and ambience playing in the Esc menu while voices, sound effects and movies pause.");
            // lane B318 (speed-16x): a button per speed instead of the left/right cycle (the owner, 2026-12-14: "we should
            // have buttons for 1/4x, 1/2x, 1x, 1.5x, 2x, 3x, 4x, 8x, 12x, 16x. Easier with buttons"). The buttons are
            // UserSettings.Speeds, the speed keys' list; the marked one is the entry nearest the saved speed.
            _speed = ChoiceRow(GamePage, "Game speed", UserSettings.SpeedLabels, () => UserSettings.SpeedIndex(_prefs.Speed), index =>
            {
                _prefs.Speed = UserSettings.Speeds[index];
                _game?.SetSpeed(Run().Speed);
                // lane B443: the player's pick; a mini-game's or a menu's ×1 hold gives nothing back over it
                if (_game != null) HandPickedSpeed?.Invoke();
            }, UserSettings.Speeds.Length / 2, "speed", wheelSteps: true,
                description: "How fast the game runs, from ¼× to 16×. Most timed mini-games drop to 1× while they run.");
            // lane B43 (always-1x): read every frame by the effects, so it takes effect at once
            ChoiceRow(3, "Flickering lights at normal speed", OffOnLabels, () => AlwaysAtOne.On ? 1 : 0,
                i => _prefs.AlwaysAtOne = i != 0, overrideArg: "always-1x",
                description: "Flickering lights and flashing waterfalls (a short list) animate at 1× whatever the game speed.");
            // lane R5 / B75: read every game update; Classic turns ragdolls off, greyed and unchangeable while Classic is on
            bool? ragdollArg = ParseRagdollArg(GameSettings.Arg("ragdolls"));
            ChoiceRow(GamePage, "KO'd fighters", RagdollLabels, () => Looks.LiveLook.Classic ? 0 : ((ragdollArg ?? _prefs.Ragdolls) ? 1 : 0),
                i => { if (Looks.LiveLook.Classic || ragdollArg.HasValue) return; _prefs.Ragdolls = i != 0; },
                overrideArg: "ragdolls", enabledWhen: () => !Looks.LiveLook.Classic,
                statusText: () => Looks.LiveLook.Classic ? RagdollLabel(_prefs, true, ragdollArg) : null,
                description: "How a knocked-out fighter falls: as a physics ragdoll, or as the game animates it. Remastered only.");
            // lane B52 (battle-cameras): the battle camera toolbar, read by the battle's HUD every update, so it takes effect at once
            // Lane B528: no separate "Battle free camera" row any more: with these controls on, F (and the bar's
            // Free button) give the battle's camera to the player. --battle-free-camera=off still forces a run off.
            ChoiceRow(3, "Battle camera controls", OffOnLabels,
                () => (FFXU.Runtime.UI.Battle.BattleCameraBar.Forced ?? _prefs.BattleCameras) ? 1 : 0,
                i => _prefs.BattleCameras = i != 0, overrideArg: "battle-cameras",
                description: BattleFreeCameraDescription(),
                descriptionWhen: () => BattleFreeCameraDescription());
            // lane B425 (ko-body): read every frame by the battle view, so it takes effect at once
            ChoiceRow(GamePage, "Keep KO'd fighters in view", OffOnLabels, () => FFXU.Runtime.Cameras.KoFraming.Enabled ? 1 : 0,
                i => _prefs.KoFraming = i != 0, overrideArg: "ko-framing",
                description: "While a KO'd fighter lies out of the picture, the battle's resting camera steps back or widens a little to show it.");
            // Optional full-party AP share (default Off): gives all party members AP at end of battle as if they had participated.
            ChoiceRow(GamePage, "AP share", OffOnLabels, () => ApShareEffective() ? 1 : 0,
                i => { if (ApShareOverridden) return; _prefs.ApShare = i != 0; },
                commandLine: ApShareOverridden);
            SettingNote(GamePage, "Gives all party members AP at the end of battle as if they had participated.");
            // lane B281 (always-sensor): optional always-on Sensor (default Off), display-only.
            ChoiceRow(GamePage, "Sensor", SensorLabels, () => AlwaysSensorEffective() ? 1 : 0,
                i => { if (AlwaysSensorOverridden) return; _prefs.AlwaysSensor = i != 0; },
                commandLine: AlwaysSensorOverridden);
            SettingNote(GamePage, "Shows fiend HP, elements, statuses, and Sensor hints while aiming without a Sensor weapon. Fiends hidden from Sensor still need Scan.");
            // lane B411 (auto-battle-results): with auto battle on, the battle results go on by themselves (default On)
            ChoiceRow(GamePage, FFXU.Runtime.UI.Battle.AutoBattleResultsSkip.RowName, OffOnLabels, () => AutoBattleResultsEffective() ? 1 : 0,
                i => { if (AutoBattleResultsOverridden) return; _prefs.SkipResultsInAutoBattle = i != 0; },
                commandLine: AutoBattleResultsOverridden, description: FFXU.Runtime.UI.Battle.AutoBattleResultsSkip.Description);
            // lane B449 (auto-sale-marks): gear like gear marked for sale is marked for sale as it arrives (default On)
            ChoiceRow(GamePage, "Auto-mark gear for sale", OffOnLabels, () => _prefs.AutoMarkGear ? 1 : 0,
                i => _prefs.AutoMarkGear = i != 0,
                description: "Remembers gear you mark for sale: the same weapon or armour (owner, slots, auto-abilities) is marked when you get it.");
            // lane B16 / B75: Classic turns pickup toasts off (unless --pickups=toast forces them), greyed and unchangeable while Classic is on
            ChoiceRow(GamePage, "Item pickups", PickupsLabels,
                () => (Looks.LiveLook.Classic && PickupToasts.Forced != true) ? 0 : ((PickupToasts.Forced ?? !_prefs.ClassicPickups) ? 1 : 0),
                i => { if (Looks.LiveLook.Classic && PickupToasts.Forced != true) return; _prefs.ClassicPickups = i == 0; },
                overrideArg: "pickups", enabledWhen: () => !(Looks.LiveLook.Classic && PickupToasts.Forced != true),
                statusText: () => (Looks.LiveLook.Classic && PickupToasts.Forced != true) ? PickupsLabel(_prefs, true, PickupToasts.Forced) : null,
                description: "What a chest gives shows as a toast (the game's window closes at once) or in the game's own window.");
            // lane B98 (msg-skip): Fast (1/10) (default) cuts unvoiced dialogue locks to 1/10 with a 0.15 s floor; Classic keeps the game's own
            ChoiceRow(GamePage, "Message skip", MessageSkipLabels, () => MessageSkipFastEffective() ? 1 : 0,
                i => { if (MessageSkipOverridden) return; _prefs.ClassicMessageSkip = i == 0; },
                commandLine: MessageSkipOverridden,
                description: "Fast lets unvoiced dialogue be dismissed after a tenth of its usual wait; Classic keeps the game's.");
            // lane B33 (cloister-skip): Ask (default) offers the panel on entering an unfinished Cloister of Trials; Off hides it
            ChoiceRow(3, "Cloister of Trials", CloisterLabels, () => Cloister.CloisterRules.AskEnabled ? 1 : 0,
                i => _prefs.CloisterSkipAsk = i != 0, overrideArg: "cloister-skip",
                description: "Ask offers to skip an unfinished Cloister of Trials when you enter it; Off never asks.");
            // lane B196 (aeon-tutorial): Skip (default) skips a story tutorial as it opens; Show plays it with a Skip button
            ChoiceRow(3, "Story tutorials", TutorialLabels, () => _prefs.AutoSkipTutorials ? 1 : 0,
                i => _prefs.AutoSkipTutorials = i != 0, overrideArg: "tutorial-skip",
                description: "Skip ends each story tutorial as it opens; Show plays it, with a Skip tutorial button.");
            // lane B248: the lightning dodge keeps the player's speed by default; x1 holds it like the other mini-games
            ChoiceRow(3, "Lightning dodge", LightningLabels, () => _prefs.LightningDodgeAtOne ? 1 : 0,
                i => _prefs.LightningDodgeAtOne = i != 0, overrideArg: "lightning-dodge-1x",
                description: "The Thunder Plains lightning dodge keeps your game speed, or runs at 1× like the other mini-games.");
            // lane B283 (blitz-techcopy): Blitzball section; auto Tech Copy (default Off)
            SectionHeader(GamePage, "Blitzball");
            ChoiceRow(GamePage, Blitz.BlitzAutoTechCopy.RowName, OffOnLabels, () => BlitzAutoTechCopyEffective() ? 1 : 0,
                i => { if (BlitzAutoTechCopyOverridden) return; _prefs.BlitzAutoTechCopy = i != 0; },
                commandLine: BlitzAutoTechCopyOverridden);
            SettingNote(GamePage, Blitz.BlitzAutoTechCopy.Note);
            ChoiceRow(3, "Skip intro · next launch", OffOnLabels, () => _prefs.SkipIntro ? 1 : 0, i => _prefs.SkipIntro = i != 0, overrideArg: "skip-intro",
                description: "Skips the start-up logos and opening screens. The story's opening movie still plays.");
            // lane B14 (save-anywhere)
            ChoiceRow(3, "Save anywhere", SaveAnywhereLabels, () => _prefs.AnywhereSaves ? 1 : 0, i => _prefs.AnywhereSaves = i != 0,
                description: "Off hides Quick save, Keep as a save and the quick save key, for a run without them.");
            Choice(3, "Quick save slots", () => _prefs.QuickSlots.ToString(System.Globalization.CultureInfo.InvariantCulture), d =>
                _prefs.QuickSlots = QuickSlotChoices[Cycle(Array.IndexOf(QuickSlotChoices, NearestQuickSlots(_prefs.QuickSlots)), d, QuickSlotChoices.Length)],
                description: "How many quick saves are kept; the oldest unpinned one gives way to a new one.");
            Choice(3, "Text language · restart", () => _prefs.TextLanguage.Length == 0 ? "Game default" : _prefs.TextLanguage.ToUpperInvariant(), d =>
            {
                var codes = GameSettings.GameLanguages;
                int next = Cycle(Array.IndexOf(codes, _prefs.TextLanguage) + 1, d, codes.Length + 1);
                _prefs.TextLanguage = next == 0 ? "" : codes[next - 1];
            }, "language", description: "The language of the game's text. Game default keeps its own setting. Takes effect after a restart.");
            Choice(3, "Game folder", () => FolderChangeAvailable ? "Change…" : "After the game starts", _ => ChangeFolder(),
                description: "Choose another copy of the game, used at the next start. Only once the game has started.");
            Ui.Label(_pages[3], "ui-copy", "Voice follows the game language. Story dialogue keeps its in-game settings.");
            // lane B39 (first-person-turn): the leader faces where the First person view looks
            ChoiceRow(4, "First person turns the leader", OffOnLabels, () => _prefs.FirstPersonTurnsLeader ? 1 : 0,
                i => _prefs.FirstPersonTurnsLeader = i != 0,
                description: "In First person view, the standing party leader turns to face where you look.");
            // lane B70 (click-to-move): click/tap floor to walk, click NPC/object to talk
            ChoiceRow(4, "Click to move", OffOnLabels,
                () => (Field.ClickToMove.ClickToMoveController.Forced ?? _prefs.ClickToMove) ? 1 : 0,
                i => _prefs.ClickToMove = i != 0, overrideArg: "click-to-move",
                description: "Click or tap the floor to walk there; click a person, chest or save sphere to walk up and use it.");
            // lane B359 (hold-repeat): button row (Normal / Fast / Fastest, default Fast) live-applied to every FFXU and native menu
            _repeatSpeed = ChoiceRow(ControlsPage, "Menu repeat speed", MenuRepeat.Labels,
                () => (int)(MenuRepeat.CliOverride ?? MenuRepeat.Clamp(_prefs.MenuRepeatSpeed)),
                index =>
                {
                    if (MenuRepeat.CliOverride.HasValue) return;
                    _prefs.MenuRepeatSpeed = (int)MenuRepeat.Clamp(index);
                    MenuRepeat.Apply(_prefs.MenuRepeatSpeed);
                }, -1, overrideArg: "menu-repeat", commandLine: MenuRepeat.CliOverride.HasValue,
                description: "How fast a held direction repeats in menus: Normal, Fast or Fastest.");
            BuildControlColumns();
            // lane B273/B280: the window's range (InterfaceScale), 100% = 0.8x of the size before
            ScaleRow(InterfacePage, "Interface scale",
                description: "The size of FFXU's menus, dialogue and HUD. The range depends on the window.");
            ChoiceRow(5, "Auto-hide cursor", OffOnLabels, () => _prefs.AutoHideCursor ? 1 : 0, i => _prefs.AutoHideCursor = i != 0,
                description: "Hides the mouse pointer during play after 2.5 s without movement. Menus always show it.");
            ChoiceRow(5, "Show FPS", OffOnLabels, () => FpsHud.Visible ? 1 : 0, i => { FpsHud.Visible = i != 0; _prefs.ShowFps = FpsHud.Visible; },
                description: "A frame rate counter and a frame-time graph at the top left. The - key toggles it too.");
            // lane R3: the backdrop reads the mode each frame, so a change shows behind the menu at once.
            ChoiceRow(5, "Menu background", Looks.MenuBackgroundSettings.ModeNames, () => (int)PcMenuBackdrop.Settings.Mode, i =>
            {
                PcMenuBackdrop.Settings.Mode = (Looks.MenuBackground)i;
            }, overrideArg: "menu-background",
                description: "What shows behind the Esc menu: moving water glass, a plain blur, or a dimmed picture.");
            // lane B107 / B121 (drops-3d / spoils-classic): turning 3D models for dropped equipment on the battle results screen (both looks)
            bool spoils3dCli = Battle.SpoilsModelRules.CliOverride().HasValue;
            ChoiceRow(InterfacePage, "3D spoils", OffOnLabels, () => (Battle.SpoilsModelRules.CliOverride() ?? _prefs.Spoils3D) ? 1 : 0,
                i => { if (spoils3dCli) return; _prefs.Spoils3D = i != 0; },
                commandLine: spoils3dCli,
                description: "The battle results show dropped weapons and armour as slowly turning 3D models.");
            // lane B371 / B397 (map-fog / fog-reveal): Minimap rows (prefixed like Subtitle rows; no standalone Map header
            // since the Interface rows below are unrelated to the map).
            bool? mapFogArg = RoomMap.MapSettings.ParseSwitch(MapFogArgForTest ?? GameSettings.Arg("minimap-fog"));
            ChoiceRow(InterfacePage, "Minimap: fog of war", OffOnLabels,
                () => (mapFogArg ?? _prefs.Minimap.FogOfWar) ? 1 : 0,
                i =>
                {
                    if (mapFogArg.HasValue) return;
                    _prefs.Minimap.FogOfWar = i != 0;
                    RoomMap.MapView.Instance?.NotifyFogSettingChanged();
                }, commandLine: mapFogArg.HasValue,
                description: "Only inside Sin and the Omega Ruins: hides the parts of the map you haven't walked yet.");
            // lane B96 / B397: map number beside the room map's place name (default on with F12 dev tools, off in release)
            bool? roomNumberArg = RoomMap.MapSettings.ParseSwitch(GameSettings.Arg("minimap-room-number"));
            ChoiceRow(InterfacePage, "Minimap: room number", OffOnLabels,
                () => (roomNumberArg ?? _prefs.Minimap.ShowsRoomNumber(BuildFlavor.IsDev)) ? 1 : 0,
                i =>
                {
                    if (roomNumberArg.HasValue) return;
                    _prefs.Minimap.RoomNumber = i != 0 ? 1 : 0;
                }, commandLine: roomNumberArg.HasValue,
                description: "Shows the map's number and room code (like Map 53 · ptkl10) beside the room map's place name.");
            // Vanilla Sphere Grid background (default Off: shares Remastered field menu backdrop; On: deep-space cosmos)
            ChoiceRow(InterfacePage, "Vanilla sphere grid bg", OffOnLabels,
                () => SphereGridBackgroundRules.Enabled(_prefs.VanillaSphereGridBackground, SphereGridBackgroundRules.CliOverride) ? 1 : 0,
                i =>
                {
                    if (SphereGridBackgroundRules.CliPinned) return;
                    _prefs.VanillaSphereGridBackground = i != 0;
                },
                overrideArg: "vanilla-sphere-grid-bg", commandLine: SphereGridBackgroundRules.CliPinned,
                description: "The Sphere Grid draws the original FFX's deep-space background instead of the field menu's.");
            // lane B184 (subtitle-look): the soft dark band behind subtitles and other bare lines (off by default; in
            // both looks since lane B216)
            bool subtitleBgCli = MessageView.SubtitleBackgroundArg.HasValue;
            ChoiceRow(InterfacePage, "Subtitle background", OffOnLabels,
                () => MessageView.SubtitleBackground ? 1 : 0,
                i =>
                {
                    if (subtitleBgCli) return;
                    _prefs.SubtitleBackground = i != 0;
                    _ui.Messages?.SyncBands();
                }, commandLine: subtitleBgCli,
                description: "Draws a soft dark band behind subtitles and other lines that have no plate.");
            ChoiceRow(InterfacePage, "Subtitle speaker", MessageView.SubtitleNameStyles,
                () => MessageView.SubtitleNameStyle(_prefs.SubtitleNameStyle),
                i => _prefs.SubtitleNameStyle = i,
                description: "The speaker's name before a subtitle: tinted, in a badge, or gold. Legacy keeps it inside the text.");
            // lane B282: 50%-200% on top of Interface scale
            SubtitleScaleRow(InterfacePage, "Subtitle size",
                description: "Subtitle text size, 50% to 200%, on top of Interface scale. Confirm returns to the default.");
            // lane B217 (autosave-chocobo): Chocobo (default), Text ("Autosaving…"), or Off
            bool autosaveIndicatorCli = AutosaveChocobo.CliPinned;
            ChoiceRow(InterfacePage, "Autosave indicator", AutosaveChocobo.ModeNames,
                () => (int)AutosaveChocobo.EffectiveMode(_prefs),
                i =>
                {
                    if (autosaveIndicatorCli) return;
                    _prefs.AutosaveIndicator = i;
                }, commandLine: autosaveIndicatorCli,
                description: "What appears at the bottom right while the game autosaves: a chocobo, text or nothing.");
            // lane B463b (airship-map-design, seam 4): the airship's destination screen: the game's own list, or FFXU's
            // board on the game's 3D world map in the Glass or Minimal look (the board's V key switches the looks too)
            bool airshipMapCli = AirshipMap.AirshipMapChoice.Pinned;
            ChoiceRow(InterfacePage, "Airship map", AirshipMap.AirshipMapChoice.Labels,
                () => (int)AirshipMap.AirshipMapChoice.Current,
                i =>
                {
                    if (airshipMapCli) return;
                    _prefs.AirshipMapScreen = (int)AirshipMap.AirshipMapChoice.Clamp(i);
                    AirshipMap.AirshipMapChoice.FromSettings(AirshipMap.AirshipMapChoice.Clamp(i));
                }, commandLine: airshipMapCli,
                description: "Where to fly on the airship: the game's list, or a 3D world map in a glass or minimal look.");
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

        internal static string MapFogArgForTest;
        internal static string SkipFmvArgForTest;
        internal static string EscMusicArgForTest;
        private static bool EscMusicOverridden =>
            UserSettings.ParsePauseMusicInEscMenu(EscMusicArgForTest ?? GameSettings.Arg("esc-music")).HasValue;
        private bool EscMusicPausedEffective() => EscMusicArgForTest != null
            ? (UserSettings.ParsePauseMusicInEscMenu(EscMusicArgForTest) ?? _prefs.PauseMusicInEscMenu)
            : (_run ?? Run()).PauseMusicInEscMenu;
        internal static bool EscMusicPausedForRun() => EscMusicArgForTest != null
            ? (UserSettings.ParsePauseMusicInEscMenu(EscMusicArgForTest) ?? UserSettings.Current.PauseMusicInEscMenu)
            : UserSettings.Effective().PauseMusicInEscMenu;
        internal static string EscMusicText(bool pauseInEsc, bool overridden) =>
            (pauseInEsc ? "Pauses" : "Keeps playing") + (overridden ? " (this run)" : "");
        private static bool SkipFmvOverridden => (SkipFmvArgForTest ?? GameSettings.Arg("skip-fmv")) != null;
        private bool SkipFmvEffective() => SkipFmvArgForTest != null
            ? SkipFmvButton.SettingEnabled(_prefs.SkipFmvButton, SkipFmvArgForTest)
            : Run().SkipFmvButton;

        internal static string SkipCutsceneArgForTest;
        private static bool SkipCutsceneOverridden => (SkipCutsceneArgForTest ?? GameSettings.Arg("skip-cutscene-button")) != null;
        private bool SkipCutsceneEffective() => SkipCutsceneArgForTest != null
            ? SkipCutsceneButton.SettingEnabled(_prefs.SkipCutsceneButton, SkipCutsceneArgForTest)
            : Run().SkipCutsceneButton;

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

        internal static string AutoBattleResultsArgForTest;
        private static bool AutoBattleResultsOverridden => FFXU.Runtime.UI.Battle.AutoBattleResultsSkip.ResolveOverride(
            AutoBattleResultsArgForTest ?? GameSettings.Arg(FFXU.Runtime.UI.Battle.AutoBattleResultsSkip.ArgName)).HasValue;
        private bool AutoBattleResultsEffective() => FFXU.Runtime.UI.Battle.AutoBattleResultsSkip.IsEnabled(
            _prefs.SkipResultsInAutoBattle,
            AutoBattleResultsArgForTest ?? GameSettings.Arg(FFXU.Runtime.UI.Battle.AutoBattleResultsSkip.ArgName));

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

        /// <summary>
        /// Lane B397 (fog-reveal): optional wrapped description line drawn under any Settings row in smaller, dimmer
        /// text. Always occupies its fixed flow slot (never shown/hidden on selection or hover), so scrolling and moving
        /// the cursor never shift the page's row layout; hides with the row when <see cref="Row.Visible"/> hides it.
        /// </summary>
        private void AttachDescription(int page, Row row, string description)
        {
            if (string.IsNullOrWhiteSpace(description)) return;
            row.Description = description;
            var label = new Label(description) { enableRichText = false, pickingMode = PickingMode.Ignore, focusable = false };
            label.name = "desc-" + row.Name.ToLowerInvariant().Replace(' ', '-');
            label.AddToClassList("pc-setting-desc");
            if (!row.IsVisible) label.style.display = DisplayStyle.None;
            row.DescriptionLabel = label;
            _pages[page].Add(label);
        }

        private void Choice(int page, string name, Func<string> read, Action<int> change, string overrideArg = null, bool commandLine = false, Func<bool> visible = null, bool enabled = true, Func<bool> enabledWhen = null, string description = null, Func<string> descriptionWhen = null)
        {
            bool initialEnabled = enabled && (enabledWhen == null || enabledWhen());
            var row = new Row { Name = name, Read = read, Change = change, Visible = visible, EnabledWhen = enabledWhen, BaseEnabled = enabled, Enabled = initialEnabled, CommandLine = commandLine, DescriptionWhen = descriptionWhen };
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
            AttachDescription(page, row, description);
        }

        internal static string AntiAliasingStatusNote(int setting, bool classic, bool msaaSupported)
        {
            if (classic) return "Off (Classic look)";
            var requested = (Looks.AntiAliasing.AntiAliasingMode)Looks.AntiAliasing.AntiAliasingSettings.Clamp(setting);
            return Looks.AntiAliasing.AntiAliasingSettings.ResolveForDevice(requested, msaaSupported) != requested
                ? "MSAA unavailable" : null;
        }

        internal static string LuaModsStatusNote(bool saved, bool effective, bool commandLinePinned) =>
            !commandLinePinned && effective != saved ? (effective ? "On (this run)" : "Off (this run)") : null;

        private static int UnfocusedCapIndex(int cap)
        {
            var caps = UserSettings.UnfocusedFrameLimits;
            int idx = Array.IndexOf(caps, cap);
            if (idx >= 0) return idx;
            if (cap <= 0) return caps.Length - 1;
            int best = 0, diff = int.MaxValue;
            for (int i = 0; i < caps.Length; i++)
            {
                if (caps[i] <= 0) continue;
                int d = Math.Abs(caps[i] - cap);
                if (d < diff) { diff = d; best = i; }
            }
            return best;
        }

        private static int UnderwaterIndex(Looks.Underwater.UnderwaterLook look) => look switch
        {
            Looks.Underwater.UnderwaterLook.Atmospheric => 1,
            Looks.Underwater.UnderwaterLook.Off => 2,
            _ => 0,
        };

        private static Looks.Underwater.UnderwaterLook UnderwaterByIndex(int idx) => idx switch
        {
            1 => Looks.Underwater.UnderwaterLook.Atmospheric,
            2 => Looks.Underwater.UnderwaterLook.Off,
            _ => Looks.Underwater.UnderwaterLook.On,
        };

        /// <summary>
        /// Lane B318 / B357: a row of buttons, one per choice (<see cref="PcMenuChoiceRow"/>). Left/Right, the pad and
        /// the wheel pick the neighbour and apply it at once, as every Settings row changes on Left/Right (round the ends);
        /// confirm takes the next; a click picks at once (<see cref="PickChoice"/>).
        /// </summary>
        private PcMenuChoiceRow ChoiceRow(int page, string name, string[] labels, Func<int> read, Action<int> write,
            int split = -1, string overrideArg = null, bool commandLine = false, Func<bool> visible = null,
            bool enabled = true, Func<bool> enabledWhen = null, Func<string> statusText = null, bool wheelSteps = false,
            string description = null, Func<string> descriptionWhen = null)
        {
            bool initialEnabled = enabled && (enabledWhen == null || enabledWhen());
            var row = new Row
            {
                Name = name,
                Visible = visible,
                EnabledWhen = enabledWhen,
                BaseEnabled = enabled,
                Enabled = initialEnabled,
                CommandLine = commandLine,
                StatusText = statusText,
                DescriptionWhen = descriptionWhen,
            };
            if (enabled && (commandLine || overrideArg != null && GameSettings.Arg(overrideArg) != null)) row.Override = FromCommandLine;
            row.Choice = new PcMenuChoiceRow(_pages[page], name, labels, read, write, split, row.Override, index => PickChoice(page, row, index), wrap: true, wheelSteps: wheelSteps);
            row.Element = row.Choice.Root;
            row.Element.usageHints |= UsageHints.DynamicColor; // the selection recolours it: no re-tessellation
            if (!initialEnabled || commandLine) row.Element.AddToClassList("pc-binding-fixed");
            row.Change = d =>
            {
                if (!RowAvailable(row) || row.CommandLine) return;
                row.Choice.Step(d);
                if (row.Choice.IsAnimating) _choicesAnimating = true;
            };
            _choiceRows.Add(row.Choice);
            _rows[page].Add(row);
            AttachDescription(page, row, description);
            return row.Choice;
        }

        /// <summary>A click on one of a button row's buttons: the cursor goes to the row, the choice applies and is saved, as a step is.</summary>
        private void PickChoice(int page, Row row, int index)
        {
            if (!RowAvailable(row) || row.CommandLine || row.Choice == null) return;
            FocusRow(page, row);
            row.Choice.Pick(index);
            if (row.Choice.IsAnimating) _choicesAnimating = true;
            if (_binding == null) Persist(true);
            Refresh(page, false);
        }

        private void Audio(string name, Func<float> read, Func<bool> muted, Action<float, bool> write, string overrideArg = null, string description = null)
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
            AttachDescription(AudioPage, row, description);
        }

        /// <summary>Lane B273, lane B280: the Interface scale slider row. Keys, the pad and the wheel apply each new stop
        /// at once; a held drag applies its stop only on the release (lane B395); confirm (and the row's "100%" button)
        /// resets to 100% (<see cref="PcMenuScaleRow"/>).
        /// Saved after the change settles.</summary>
        private void ScaleRow(int page, string name, string description = null)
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
            AttachDescription(page, row, description);
        }

        /// <summary>Lane B282: the Subtitle size slider row (50%-200% on top of Interface scale). Steps and drags apply
        /// live; Confirm or the Reset button returns to the default (140%, lane B322). Greyed and locked when
        /// <c>--subtitle-scale</c> is set.</summary>
        private void SubtitleScaleRow(int page, string name, string description = null)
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
            AttachDescription(page, row, description);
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
            // lane B520: the note names the Free camera key as bound, and Refresh keeps it following a rebind
            _bindingNoteLabel = Ui.Label(ffxu, "ui-copy", BindingNoteText());
            _bindingNoteLabel.AddToClassList("pc-binding-note");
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
        internal int SelectedRowForTest => _inRows ? _row : -1;
        internal int RowCountForTest => _rows[_page].Count;

        private void ScrollRowIntoView(int page, Row row)
        {
            if (_pages[page].panel == null) return;
            if (row.DescriptionLabel != null && row.IsVisible) _pages[page].ScrollToIfChild(row.DescriptionLabel);
            _pages[page].ScrollToIfChild(row.Element);
        }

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
            ScrollRowIntoView(_page, rows[_row]);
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
            if (row.Entry == null) _relay?.Cancel(); // a click on another row: the field is left without applying
            _page = page; _row = index; _inRows = true;
            Highlight();
        }
        private void Change(Row row, int step)
        {
            if (!RowAvailable(row)) return;
            row.Change(step);
            if (row.Entry != null) { Refresh(_page, false); return; } // it only opened; saved when the text is taken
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
            RefreshSoundtrackState(); // lane B517: each open reads the save's soundtrack again
            if (DeveloperPageIndex >= 0 && _developerVersion != DeveloperPage.Version) { BuildDeveloperPage(); Refresh(DeveloperPageIndex, true); }
            if (_modsVersion != ModsPage.Version) { ReconcileModsPage(animate: false, Now()); Refresh(ModsPageIndex, true); }
            else if (_modsCardStateVersion != ModsPage.CardStateVersion) { SyncModsCardsInPlace(animate: false, Now()); Refresh(ModsPageIndex, false); }
            RefreshModKeys(); // lane B91
            // Values that change outside the menu (Show FPS on '-', the window mode, bindings) are read once per open.
            for (int i = 0; i < _pages.Length; i++) Refresh(i, false, animate: false);
            for (int i = 0; i < _audio.Count; i++) _audio[i].Refresh();
            _scale?.Refresh(); // lane B273
            _subtitleScale?.Refresh(); // lane B282
            SetCategory(RememberedPage(_prefs.SettingsPage, Categories.Length)); // lane B182: the page shown last
        }
        /// <summary>The page to open on: the one shown last, or the first when that page no longer exists (the
        /// Developer page in a release build, a settings file from a build with more pages).</summary>
        internal static int RememberedPage(int saved, int pages) => saved >= 0 && saved < pages ? saved : 0;
        internal void Hide() { CancelEntry(); _open = false; Move(_stack, false); _binding = null; FlushSave(); }
        internal void SetCategory(int page)
        {
            if (page != _page) CancelEntry(); // an open value field stays behind with its page
            Move(_stack, true);
            ShowPage(_page, false); _page = page; _row = FirstEnabled(page); _inRows = false; ShowPage(_page, true);
            if (page == AudioPage)
            {
                RefreshSoundtrackState(); // lane B517: the page's save value may have changed while closed (config menu, load)
                RefreshSoundtrackRow(); // lane B517: only this row shows the new state (a whole-page Refresh re-reads every row, whose Run() reads clone the settings)
            }
            Highlight(); // labels are current: they are rebuilt when a value changes, not on every visit
            if (_prefs.SettingsPage != page) { _prefs.SettingsPage = page; Persist(false); } // lane B182: remembered
        }
        /// <summary>Lane B517: re-reads the save's soundtrack value and whether the switch can run (unless a switch is pending).</summary>
        private void RefreshSoundtrackState()
        {
            if (_soundtrackTicket > 0) return;
            SetSoundtrackState(SoundtrackToggle.Read());
        }
        /// <summary>Lane B517: stores the state and rebuilds its description only when the state changed (no allocation per frame).</summary>
        private void SetSoundtrackState(SoundtrackToggle.State next)
        {
            if (next.Value == _soundtrackState.Value && next.Available == _soundtrackState.Available && next.Reason == _soundtrackState.Reason) return;
            _soundtrackState = next;
            _soundtrackDescription = SoundtrackToggle.Describe(next);
        }
        /// <summary>Lane B517: redraws the Soundtrack row from the cached state (no other row is re-read, so opening the page allocates nothing).</summary>
        private void RefreshSoundtrackRow()
        {
            var rows = _rows[AudioPage];
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Name != "Soundtrack" || row.Choice == null) continue;
                bool en = row.BaseEnabled && row.EnabledWhen();
                if (en != row.Enabled)
                {
                    row.Enabled = en;
                    row.Element?.EnableInClassList("pc-binding-fixed", !en || row.CommandLine);
                    row.Text = null;
                }
                if (_soundtrackDescription != row.Description)
                {
                    row.Description = _soundtrackDescription;
                    if (row.DescriptionLabel != null) row.DescriptionLabel.text = _soundtrackDescription;
                }
                row.Choice.Refresh(false);
                return;
            }
        }
        /// <summary>Lane B517: the Soundtrack row's write: 0 Arranged, 1 Original. Queues the game-thread switch now.</summary>
        private void ChangeSoundtrack(int index)
        {
            if (_soundtrackTicket > 0)
            {
                // Lane B517 (review): a step while the first switch is still running. The row has already
                // advanced its marked button from the optimistic value, so remember this choice and let
                // TickSoundtrack apply it when the ticket answers — overwriting any earlier queued step, so
                // rapid steps settle on the LAST choice (TickSoundtrack skips it when it equals the answer).
                _soundtrackPending = true;
                _soundtrackPendingIndex = index;
                return;
            }
            index = index == 0 ? 0 : 1;
            if (SoundtrackToggle.ProbeSetForTest)
            {
                if (SoundtrackToggle.HoldTicketForTest) // lane B517 review: hold the ticket pending (see SoundtrackToggle)
                {
                    long held = SoundtrackToggle.Apply(index); // marks the probe value, counts the call
                    _soundtrackState.Value = index;
                    if (held > 0) _soundtrackTicket = held;
                    return;
                }
                SoundtrackToggle.ApplyCallsForTest++;
                SoundtrackToggle.AppliedIndexForTest = index;
                SoundtrackToggle.ProbeForTest = new SoundtrackToggle.State { Value = index, Available = true, Reason = "" };
                SetSoundtrackState(SoundtrackToggle.ProbeForTest);
                return;
            }
            SoundtrackToggle.State before = _soundtrackState;
            _soundtrackState.Value = index;
            long ticket = SoundtrackToggle.Apply(index);
            if (ticket <= 0)
            {
                _soundtrackState = before;
                return;
            }
            _soundtrackTicket = ticket;
        }
        /// <summary>Lane B517: polls a pending soundtrack switch; when the game thread answers, re-reads the state.</summary>
        private void TickSoundtrack()
        {
            if (_soundtrackTicket <= 0) return;
            FfxGame.GrantState st = SoundtrackToggle.Poll(_soundtrackTicket, out bool ok, out int saveByte, out string error);
            if (st == FfxGame.GrantState.Pending) return;
            _soundtrackTicket = 0;
            if (st == FfxGame.GrantState.Unknown) SetSoundtrackState(SoundtrackToggle.State.Unavailable("the game did not answer"));
            else
            {
                SetSoundtrackState(SoundtrackToggle.Read());
                if (ok) _soundtrackState.Value = saveByte == 1 ? 1 : 0;
            }
            RefreshSoundtrackRow(); // lane B517 (see SetCategory: no whole-page re-read)
            if (_soundtrackPending) // lane B517: a step made while the switch above ran, applied once it settles
            {
                _soundtrackPending = false;
                if (ok && _soundtrackState.Value != _soundtrackPendingIndex) ChangeSoundtrack(_soundtrackPendingIndex);
            }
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
                ScrollRowIntoView(_page, rows[_row]);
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
            if (_page == ModsPageIndex && _row >= 0 && _row < _rows[_page].Count)
            {
                var cur = _rows[_page][_row];
                if (cur.ModCard != null && cur.ModCard.Expanded)
                {
                    SetModCardExpanded(cur.ModCard, false);
                    return true;
                }
            }
            _inRows = false; Highlight(); return true;
        }
        /// <summary>Lane B273: the Interface scale row, for tests.</summary>
        internal PcMenuScaleRow ScaleRowForTest => _scale;
        /// <summary>Lane B282: the Subtitle size row, for tests.</summary>
        internal PcMenuSubtitleScaleRow SubtitleScaleRowForTest => _subtitleScale;
        /// <summary>Lane B505: a named audio row, for tests and the live self-test; null when there is no such row.</summary>
        internal PcMenuAudioRow AudioRowForTest(string name)
        {
            for (int i = 0; i < _audio.Count; i++)
                if (string.Equals(_audio[i].Name, name, StringComparison.Ordinal)) return _audio[i];
            return null;
        }
        /// <summary>A slider value field is open (lane B505): Enter applies it, Esc or pad B cancels it, and no other
        /// key of the menu's own acts while it is open.</summary>
        internal bool EntryEditing
        {
            get
            {
                for (int i = 0; i < _audio.Count; i++) if (_audio[i].Slider.Editing) return true;
                return (_scale != null && _scale.Slider.Editing)
                    || (_subtitleScale != null && _subtitleScale.Slider.Editing)
                    || (_relay != null && _relay.Editing);
            }
        }
        /// <summary>Enter in the open value field: the row parses, clamps, snaps and applies the typed text.</summary>
        internal void CommitEntry()
        {
            for (int i = 0; i < _audio.Count; i++) if (_audio[i].Slider.Editing) { _audio[i].Slider.CommitEntry(); return; }
            if (_scale != null && _scale.Slider.Editing) { _scale.Slider.CommitEntry(); return; }
            if (_subtitleScale != null && _subtitleScale.Slider.Editing) { _subtitleScale.Slider.CommitEntry(); return; }
            if (_relay != null && _relay.Editing) { _relay.Commit(); Refresh(ModsPageIndex, false); }
        }
        /// <summary>Esc (or pad B) in the open value field: closes it and leaves the value as it was.</summary>
        internal void CancelEntry()
        {
            for (int i = 0; i < _audio.Count; i++) if (_audio[i].Slider.Editing) { _audio[i].Slider.CancelEntry(); return; }
            if (_scale != null && _scale.Slider.Editing) { _scale.Slider.CancelEntry(); return; }
            if (_subtitleScale != null && _subtitleScale.Slider.Editing) { _subtitleScale.Slider.CancelEntry(); return; }
            if (_relay != null && _relay.Editing) { _relay.Cancel(); Refresh(ModsPageIndex, false); }
        }
        /// <summary>The Multiplayer relay row, for the self-check.</summary>
        internal PcMenuTextRow RelayRowForTest => _relay;
        /// <summary>EditMode tests: the relay row's text, as typing it would leave it.</summary>
        internal void SetEntryTextForTest(string text) => _relay.SetTextForTest(text);
        /// <summary>Lane B318: the Game speed button row, for tests and the self-check.</summary>
        internal PcMenuChoiceRow SpeedRowForTest => _speed;
        /// <summary>Lane B359: the Menu repeat speed button row on Controls, for tests.</summary>
        internal PcMenuChoiceRow RepeatSpeedRowForTest => _repeatSpeed;
        internal string SpeedRowLayout(out bool fits) => _speed.LayoutReport(out fits);
        internal IReadOnlyList<PcMenuChoiceRow> ChoiceRowsOnPageForTest(int page)
        {
            var list = new List<PcMenuChoiceRow>();
            foreach (var r in _rows[page])
                if (r.Choice != null) list.Add(r.Choice);
            if (page == ModsPageIndex)
            {
                for (int i = 0; i < _modCards.Count; i++)
                {
                    var card = _modCards[i];
                    if (card.Leaving || !card.Expanded) continue;
                    var settings = card.ActiveSettings;
                    for (int k = 0; k < settings.Count; k++)
                        if (settings[k].Choice != null) list.Add(settings[k].Choice);
                }
            }
            return list;
        }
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
                if (r.Name == name)
                {
                    if (r.Choice != null)
                    {
                        string status = r.StatusText?.Invoke();
                        if (!string.IsNullOrEmpty(status))
                            text = r.Override != null ? $"{r.Name}{r.Override}  {status}" : status;
                        else if (r.Override != null)
                            text = $"{r.Name}{r.Override}  {r.Choice.ValueText}";
                        else
                            text = r.Choice.ValueText;
                        return true;
                    }
                    text = r.Button?.text ?? r.Scale?.ValueText ?? r.SubtitleScale?.ValueText ?? r.Entry?.ValueText ?? r.Text ?? "";
                    return true;
                }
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
        /// <summary>Lane B439: whether a choice row's button <paramref name="index"/> can be picked now.</summary>
        internal bool TryChoiceAvailableForTest(int page, string name, int index, out bool available)
        {
            foreach (var r in _rows[page])
                if (r.Name == name && r.Choice != null)
                {
                    available = r.Choice.IsChoiceAvailable(index);
                    return true;
                }
            available = false; return false;
        }
        internal bool TryRowDescriptionForTest(int page, string name, out string description, out Label label)
        {
            foreach (var r in _rows[page])
                if (r.Name == name)
                {
                    description = r.Description;
                    label = r.DescriptionLabel;
                    return true;
                }
            description = null; label = null; return false;
        }

        /// <summary>Lanes B520/B528: the Battle camera controls row's description, naming the Free camera key as bound.</summary>
        private string BattleFreeCameraDescription()
        {
            string key = FfxuKeys.KeyName(FfxuKeys.KeyOf(_prefs, FfxuAction.FreeCamera));
            return $"With battle camera controls on, {key} in battle moves the camera by mouse and WASD; {key} again gives the menus back.";
        }

        /// <summary>Lane B520 item 3: the Controls page note, naming the Free camera key as bound.</summary>
        private string BindingNoteText()
        {
            string key = FfxuKeys.KeyName(FfxuKeys.KeyOf(_prefs, FfxuAction.FreeCamera));
            return $"Grey keys are fixed. Camera keys count only in Third, First person or Free; {key} also in a battle with its free camera on.";
        }

        /// <summary>Lane B520 item 3: the Controls page note that names the Free camera key as bound; Refresh keeps it following.</summary>
        private Label _bindingNoteLabel;

        /// <summary>Lane B520: the Controls page note that follows a bound key (its label), for the bound-key strings test.</summary>
        internal bool TryBindingNoteForTest(out Label label)
        {
            label = _bindingNoteLabel;
            return label != null;
        }
        /// <summary>What a row is (lane B406): the Settings-descriptions test describes the settings alone.</summary>
        internal enum RowKind { Setting, Binding, ModCard, ModSetting, Developer }

        /// <summary>
        /// Lane B406: every row of a page in order, with its kind, its description and the elements that show the two.
        /// <see cref="RowKind.Setting"/> is a row the shared helpers build (a stepper, a button row, a slider);
        /// a <see cref="RowKind.Binding"/> is a Controls key binding, a mod card is a Mods page card or one of its
        /// inner settings, and a developer row is on the Developer page (dev builds only).
        /// </summary>
        internal IReadOnlyList<(string Name, RowKind Kind, string Description, VisualElement Element, Label Label)> RowsForTest(int page)
        {
            var list = new List<(string, RowKind, string, VisualElement, Label)>(_rows[page].Count);
            foreach (var r in _rows[page])
            {
                RowKind kind = r.ModCard != null ? (r.ModSetting != null ? RowKind.ModSetting : RowKind.ModCard)
                    : r.Column >= 0 ? RowKind.Binding
                    : page == DeveloperPageIndex ? RowKind.Developer
                    : RowKind.Setting;
                list.Add((r.Name, kind, r.Description, r.Element, r.DescriptionLabel));
            }
            return list;
        }

        /// <summary>Enter or the pad's South on a row: a slider row's own confirm (mute, back to 100%), a typed row's field,
        /// else a step.</summary>
        private void Confirm(Row row) => Change(row, row.Audio != null || row.Scale != null || row.SubtitleScale != null || row.Entry != null ? 0 : 1);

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
                ScrollRowIntoView(page, r);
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
        private void Refresh(int page, bool all, bool animate = true)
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
                        var disp = vis ? DisplayStyle.Flex : DisplayStyle.None;
                        row.Element.style.display = disp;
                        if (row.DescriptionLabel != null) row.DescriptionLabel.style.display = disp;
                    }
                }
                if (row.DescriptionWhen != null)
                {
                    string desc = row.DescriptionWhen();
                    if (desc != row.Description)
                    {
                        row.Description = desc;
                        if (row.DescriptionLabel != null) row.DescriptionLabel.text = desc;
                    }
                }
                if (row.Choice != null)
                {
                    row.Choice.Refresh(animate && _open); // lane B318 / B357: its button follows the value (the speed keys and F7 change it too)
                    if (row.Choice.IsAnimating) _choicesAnimating = true;
                    if (row.StatusText != null)
                    {
                        string st = row.StatusText();
                        row.Choice.SetNote(!string.IsNullOrEmpty(st) ? st : null);
                    }
                }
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
            // lane B520: the Controls note that names a bound key follows it (once per Refresh of its page, when changed)
            if (page == ControlsPage && _bindingNoteLabel != null)
            {
                string note = BindingNoteText();
                if (note != _bindingNoteLabel.text) _bindingNoteLabel.text = note;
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
                else if (rows[i].Entry != null) rows[i].Entry.Select(selected);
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
        internal static readonly int[] QuickSlotChoices = { 3, 5, 10, 15, 20, 30, 50 };
        internal static int NearestQuickSlots(int slots)
        {
            int best = QuickSlotChoices[0];
            foreach (int choice in QuickSlotChoices) if (Math.Abs(choice - slots) < Math.Abs(best - slots)) best = choice;
            return best;
        }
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
            _startChoice = null;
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
            // Settings), not here: DisplayServer.MainDisplay marshals the display's name, a new string each call.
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
            _startChoice = DisplayChoice.FromSaved(saved.Width, saved.Height, saved.WindowMode, saved.Monitor);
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
            MenuRepeat.Apply(settings.MenuRepeatSpeed);
        }

        /// <summary>The native per-channel levels; call once the game runs, and on change only.</summary>
        internal static void ApplyGameVolumes(FfxGame game, UserSettings s)
        {
            if (game == null || !game.IsRunning) return;
            game.SetAudioVolume(AudioVolume.Music, Level(s.Music, s.MuteMusic));
            game.SetAudioVolume(AudioVolume.Sfx, Level(s.Effects, s.MuteEffects));
            game.SetAudioVolume(AudioVolume.Voice, Level(s.Voice, s.MuteVoice));
            Media.AudioReplacementView.LevelsChanged();
        }
        private static int Level(float value, bool muted) => muted ? 0 : Mathf.Clamp(Mathf.RoundToInt(value * 100), 0, 100);

        // A batch editor on a host with no display (x-left) dies inside GetDisplayLayout (signo 11, addr near
        // null). The player is never batch mode, so a real window still reads the layout. The call itself goes
        // through DisplayServer (lane B566): without a display server none is made, batch or not.
        private static void ReadDisplayLayout(List<DisplayInfo> into)
        {
            if (Application.isBatchMode) return;
            DisplayServer.Layout(into);
        }

        private static int CurrentMonitor()
        {
            var displays = new List<DisplayInfo>(); ReadDisplayLayout(displays);
            var current = DisplayServer.MainDisplay;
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
            var disp = DisplayServer.MainDisplay;
            if (disp.width >= 320 && disp.height >= 240) { width = disp.width; height = disp.height; return; }
            var cur = DisplayServer.CurrentResolution;
            width = cur.width >= 320 ? cur.width : Screen.width;
            height = cur.height >= 240 ? cur.height : Screen.height;
        }

        private static void ApplyWindow(DisplayChoice choice)
        {
            if (choice.ForcesSize || choice.ForcesMode)
            {
                var mode = choice.ForcesMode ? Modes[choice.WindowMode] : DisplayServer.WindowMode;
                if (mode == FullScreenMode.ExclusiveFullScreen && Application.platform != RuntimePlatform.WindowsPlayer) mode = FullScreenMode.FullScreenWindow;
                int width = choice.Width > 0 ? choice.Width : Screen.width;
                int height = choice.Height > 0 ? choice.Height : Screen.height;
                if (mode == FullScreenMode.FullScreenWindow && !choice.SizeFromCommandLine)
                {
                    if (!FullscreenToggle.IsFullscreen(DisplayServer.WindowMode) && Screen.width >= 320 && Screen.height >= 240)
                    {
                        bool hasPos = !Application.isBatchMode;
                        Vector2Int pos = hasPos ? DisplayServer.WindowPosition : default;
                        Fullscreen.ObserveWindowed(Screen.width, Screen.height, true, hasPos, pos.x, pos.y);
                        if (hasPos)
                        {
                            var disp = DisplayServer.MainDisplay;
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
                if (_apply.Request(width, height, (int)mode, Screen.width, Screen.height, (int)DisplayServer.WindowMode,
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
            ToggleSource(_apply, DisplayServer.WindowMode, Screen.width, Screen.height,
                out var currentMode, out int screenW, out int screenH, out bool live);
            MonitorSize(out int monW, out int monH);
            bool hasPos = live && !Application.isBatchMode && !FullscreenToggle.IsFullscreen(currentMode);
            Vector2Int pos = hasPos ? DisplayServer.WindowPosition : default;
            if (hasPos)
            {
                var disp = DisplayServer.MainDisplay;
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

        /// <summary>What settings.json held at the start. A run that never writes the file (<see cref="UserSettings.HoldsFile"/>)
        /// keeps Unity's prefs on it: they lie outside the data folder, and the player's next start would open on a check's size.</summary>
        private static DisplayChoice? _startChoice;
        internal static DisplayChoice ScreenPrefsFor(UserSettings saved, DisplayChoice? start) => UserSettings.HoldsFile && start is { } kept
            ? kept : DisplayChoice.FromSaved(saved.Width, saved.Height, saved.WindowMode, saved.Monitor);

        private static void WriteSavedScreenPrefs(UserSettings settings)
        {
            var saved = ScreenPrefsFor(settings, _startChoice);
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
            if (_apply.Request(width, height, (int)FullScreenMode.Windowed, Screen.width, Screen.height, (int)DisplayServer.WindowMode,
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
                if (_apply.OnConfigure(Screen.width, Screen.height, (int)DisplayServer.WindowMode, now))
                {
                    Debug.Log($"ffx: display: configure {Screen.width}x{Screen.height} undid {width}x{height}; applying again");
                    Screen.SetResolution(width, height, (FullScreenMode)mode);
                    return;
                }
                if (!_apply.Pending && Sizes.CommandLineOwns)
                    WriteSavedScreenPrefs(UserSettings.Current);
            }
            if (!Application.isBatchMode && Fullscreen.ShouldRestorePosition(_apply.Pending, DisplayServer.WindowMode, now, out int rx, out int ry))
                RestoreWindowedPosition(rx, ry);
        }

        private static void RestoreWindowedPosition(int x, int y)
        {
            var disp = _hasLastWindowedDisplay ? _lastWindowedDisplay : DisplayServer.MainDisplay;
            var displays = new List<DisplayInfo>();
            ReadDisplayLayout(displays);
            bool found = false;
            for (int i = 0; i < displays.Count; i++)
                if (displays[i].Equals(disp)) { disp = displays[i]; found = true; break; }
            if (!found) disp = DisplayServer.MainDisplay;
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
            var displays = new List<DisplayInfo>(); ReadDisplayLayout(displays);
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
            // Never overwrite ProjectSettings' pipeline references outside Play mode (EditMode tests would serialize {fileID: 0}).
            if (Application.isPlaying && !_pipelineCopied && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset shipped)
            {
                var copy = UnityEngine.Object.Instantiate(shipped);
                copy.name = shipped.name + " (runtime)";
                GraphicsSettings.defaultRenderPipeline = copy;
                QualitySettings.renderPipeline = copy;
                _pipelineCopied = true;
            }
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp && _pipelineCopied)
            {
                urp.renderScale = Looks.Upscale.UpscaleSettings.EffectiveRenderScale(s.RenderScale, Has3dMap());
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

        /// <summary>Lane B395: a 3D map is loaded. A 2D room (layers only, or nothing loaded) is not.</summary>
        private static bool Has3dMap() => StateView3D.Instance != null && StateView3D.Instance.Has3dMap;

        private static bool _scaleRoomKnown;
        private static bool _scaleRoomWas3d;
        /// <summary>Lane B395: walking between a 3D room and a 2D room retakes the pipeline scale without a settings change.
        /// The first tick always applies, so a 2D room that is current when the pipeline copy appears is native too.</summary>
        private static void TickRenderScaleRoom()
        {
            if (!_pipelineCopied) return;
            bool has3d = Has3dMap();
            if (_scaleRoomKnown && has3d == _scaleRoomWas3d) return;
            _scaleRoomKnown = true;
            _scaleRoomWas3d = has3d;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
                urp.renderScale = Looks.Upscale.UpscaleSettings.EffectiveRenderScale(UserSettings.Effective().RenderScale, has3d);
        }
        private static bool _focused = true;
        private static void OnFocus(bool focused) { _focused = focused; ApplyAudio(UserSettings.Effective()); }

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
        /// <summary>Lane B470 self-test: the Audio page's own apply path for a run copy of the settings (nothing saved).</summary>
        internal static void ApplyAudioForTest(UserSettings s) => ApplyAudio(s);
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
                bool modsCliPinned = GameSettings.Flag("no-mods") || GameSettings.Flag("mods");
                ChoiceRow(page, "Lua mods", OffOnLabels,
                    () => UserSettings.ModsForRun(_prefs.Mods, GameSettings.Arg, GameSettings.Flag, UserSettings.Automated) ? 1 : 0,
                    i => { if (modsCliPinned) return; _prefs.Mods = i != 0; },
                    commandLine: modsCliPinned,
                    statusText: () => LuaModsStatusNote(_prefs.Mods,
                        UserSettings.ModsForRun(_prefs.Mods, GameSettings.Arg, GameSettings.Flag, UserSettings.Automated),
                        modsCliPinned),
                    description: "Whether the Lua mods in FFXU's mods folder run. Off stops them all; On loads them again.");
                _modsTopRows.Add(_rows[page][_rows[page].Count - 1]);
                _modsStatus = Ui.Label(_pages[page], "ui-copy", ModsPage.Status);
                // lane B290: the mods' actions (the same page as Esc › Mods) and the cheat gate
                Choice(page, "Mod actions", ModActionsText, _ => OpenModActions?.Invoke(), enabledWhen: () => ModActions.Count > 0,
                    description: "Opens the Esc menu's Mods page, which lists the actions the installed mods offer.");
                _modActionsRow = _rows[page][_rows[page].Count - 1];
                _modsTopRows.Add(_modActionsRow);
                ChoiceRow(page, "Allow cheat mods", OffOnLabels,
                    () => (_prefs.AllowCheatMods || GameSettings.Flag("allow-cheat-mods")) ? 1 : 0,
                    i => { if (GameSettings.Flag("allow-cheat-mods")) return; _prefs.AllowCheatMods = i != 0; },
                    commandLine: GameSettings.Flag("allow-cheat-mods"),
                    description: "Lets mods run game-changing actions (cheats). Off, every mod is refused them.");
                _modsTopRows.Add(_rows[page][_rows[page].Count - 1]);
                // lane B595: the network gate, beside the cheat gate
                ChoiceRow(page, "Allow network mods", OffOnLabels,
                    () => (_prefs.AllowNetworkMods || GameSettings.Flag("allow-network-mods")) ? 1 : 0,
                    i => { if (GameSettings.Flag("allow-network-mods")) return; _prefs.AllowNetworkMods = i != 0; },
                    commandLine: GameSettings.Flag("allow-network-mods"),
                    description: "Lets mods that ask use a multiplayer relay, start, stop or hold battles and move you to another room. Off, none can.");
                _modsTopRows.Add(_rows[page][_rows[page].Count - 1]);
                RelayRow(page);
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

        private const string RelayDescription = "Where network mods connect: tcp://, ws:// or wss://. Empty is the public relay. Counts from the next connection on.";

        /// <summary>The relay's address: shown as its host, typed whole (a path can hold a secret).</summary>
        private void RelayRow(int page)
        {
            bool pinned = GameSettings.Arg("net-relay") != null || GameSettings.Flag("net-relay");
            var row = new Row { Name = "Multiplayer relay", CommandLine = pinned };
            row.Entry = _relay = new PcMenuTextRow(_pages[page], row.Name, NetAddress.MaxLength,
                () => pinned ? RelayText(GameSettings.Arg("net-relay") ?? "") + FromCommandLine
                    : string.IsNullOrWhiteSpace(_prefs.NetworkRelay) ? "Public relay (" + RelayText(NetAddress.PublicRelay) + ")" : RelayText(_prefs.NetworkRelay),
                () => _prefs.NetworkRelay ?? "",
                text =>
                {
                    text = text.Trim();
                    if (text.Length > 0 && NetAddress.Parse(text, out string why) == null) return why;
                    if (text == _prefs.NetworkRelay) return null;
                    _prefs.NetworkRelay = text;
                    Persist(true);
                    return null;
                }, pinned, () => FocusRow(page, row));
            row.Element = row.Entry.Root;
            row.Element.usageHints |= UsageHints.DynamicColor;
            row.Change = d => { if (d == 0) row.Entry.Open(); };
            row.DescriptionWhen = () => _relay.Refused is { } why ? "Not saved: " + why + "." : RelayDescription;
            _rows[page].Add(row);
            AttachDescription(page, row, RelayDescription);
        }

        private static string RelayText(string address) => NetAddress.Parse(address, out _)?.Display ?? "not a valid address";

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
                    var created = new PcMenuModCard(model, OnModCardToggle, OnModCardExpandToggle, OnModSettingStep, OnModSettingPick,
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
                        if (s.Model.Kind == ModsPage.SettingKind.List) continue; // nothing to choose on a list row (B485)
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
                _pages[ModsPageIndex].ScrollToIfChild(_rows[ModsPageIndex][_row].Element);
        }

        private void OnModSettingStep(PcMenuModCard card, PcMenuModCard.SettingEntry entry, int dir)
        {
            if (card.Leaving || entry.Leaving) return;
            FocusModSetting(card, entry);
            if (entry.Choice != null)
            {
                entry.Choice.Step(dir);
                if (entry.Choice.IsAnimating) _modsAnimating = true;
            }
            else
            {
                entry.Model.Step?.Invoke(dir);
            }
            card.RefreshSettingValues(force: false);
            Refresh(ModsPageIndex, false);
        }

        private void OnModSettingPick(PcMenuModCard card, PcMenuModCard.SettingEntry entry, int index)
        {
            if (card.Leaving || entry.Leaving || entry.Choice == null) return;
            FocusModSetting(card, entry);
            entry.Choice.Pick(index);
            if (entry.Choice.IsAnimating) _modsAnimating = true;
            card.RefreshSettingValues(force: false);
            Refresh(ModsPageIndex, false);
        }

        private bool AnyModCardAnimating()
        {
            for (int i = 0; i < _modCards.Count; i++)
                if (_modCards[i].IsAnimating || _modCards[i].Leaving) return true;
            return false;
        }

        private void TickChoiceRows(double now)
        {
            if (!_choicesAnimating) return;
            bool anyLeft = false;
            for (int i = 0; i < _choiceRows.Count; i++)
                if (_choiceRows[i].Tick(now)) anyLeft = true;
            _choicesAnimating = anyLeft;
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
                if (_page == ModsPageIndex && _pages[ModsPageIndex].panel != null && _inRows && _row >= 0 && _row < _rows[ModsPageIndex].Count)
                    _pages[ModsPageIndex].ScrollToIfChild(_rows[ModsPageIndex][_row].Element);
                if (!_scrollOpeningCard.DrawerAnimatingOpen)
                    _scrollOpeningCard = null;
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
            TickRenderScaleRoom(); // lane B395
            // Only when the window size, mode or the command-line hold changed: an idle open frame must not allocate.
            bool holdEnded = _rows[DisplayPage].Count > 0 && !CommandLineOwnsSize && _rows[DisplayPage][0].Override != null;
            bool moved = Sizes.Live && (Sizes.LiveWidth != _shownW || Sizes.LiveHeight != _shownH);
            var mode = DisplayServer.WindowMode;   // an editor with no display server must not ask Screen (lane B566)
            bool modeChanged = mode != _shownMode;
            if (holdEnded) _rows[DisplayPage][0].Override = null;
            if (moved) { _shownW = Sizes.LiveWidth; _shownH = Sizes.LiveHeight; }
            if (modeChanged) _shownMode = mode;
            if (open && (holdEnded || moved || modeChanged)) Refresh(DisplayPage, false);
            if (open)
            {
                if (_modsVersion != ModsPage.Version) { ReconcileModsPage(animate: true, now); Refresh(ModsPageIndex, true); }
                else if (_modsCardStateVersion != ModsPage.CardStateVersion) { SyncModsCardsInPlace(animate: true, now); Refresh(ModsPageIndex, false); }
                if (_modsAnimating) TickModCards(now);
                if (_choicesAnimating) TickChoiceRows(now);
            }
            if (open) TickSoundtrack(); // lane B517: a pending soundtrack switch's answer
            if (open) RefreshModKeys(); // lane B91
            if (open) _scale?.Tick(PointerHeld(), now); // lane B273, B280, B395: held drag applies on release only
            else _scale?.Release(); // lane B280: a menu closed mid-drag keeps the stop it was on
            if (open) _relay?.Tick();
            if (open) _subtitleScale?.Tick(); // lane B282
            else if (EntryEditing) CancelEntry(); // lane B505: a menu closed mid-entry leaves the value as it was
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

        /// <summary>EditMode test helper: steps a named row on <paramref name="page"/> by <paramref name="delta"/>.</summary>
        internal void StepRowForTest(int page, string name, int delta)
        {
            if (page < 0 || page >= _rows.Length) return;
            foreach (var r in _rows[page])
            {
                if (string.Equals(r.Name, name, StringComparison.Ordinal))
                {
                    if (!r.CommandLine && r.Enabled) { r.Change?.Invoke(delta); Refresh(page, false); }
                    return;
                }
            }
        }
        internal void RefreshForTest(int page) => Refresh(page, false);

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
                DisplayServer.WindowMode == FullScreenMode.Windowed, now);
        }
    }
}
