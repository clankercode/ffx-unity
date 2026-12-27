// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/UserSettings.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Unity keeps its own persisted settings and run overrides.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime
{
    [Serializable]
    public sealed class UserSettings
    {
        private static UserSettings _current;
        public static UserSettings Current => _current ??= Load(Paths.Data);

#if UNITY_EDITOR
        /// <summary>
        /// Set by the EditMode assembly's SetUpFixture. While set, <see cref="Save"/> refuses the machine's real data
        /// folder and any other non-temp folder, so a test can never write the developer's settings.
        /// </summary>
        internal static bool RealDataGuard { get; set; }

        /// <summary>Tests: forget the loaded settings and the automated-run flag (the next read starts from defaults).</summary>
        internal static void ResetForTest()
        {
            _current = null;
            _automated = null;
            _holdsFile = null;
            _held = null;
        }
#endif

        /// <summary>
        /// Whether <see cref="Save"/> keeps the settings in memory, where <see cref="Load"/> finds them, and leaves
        /// settings.json alone. So it is in a run that ends itself without a <c>--data-dir</c> of its own: a self-test
        /// steps rows, switches the look and opens pages, each of which saves, and on the player's profile that stayed
        /// behind (the slider check's relay address). Nothing is put back at the end, so a crash or a kill leaves
        /// nothing either. A self-test that must not change its own data folder sets it.
        /// </summary>
        internal static bool HoldsFile
        {
            get => _holdsFile ??= HoldsFileFor(Environment.GetCommandLineArgs());
            set => _holdsFile = value;
        }
        private static bool? _holdsFile;
        private static string _held;
        internal static bool HoldsFileFor(string[] args) => Boot.IsSelfEnding(args) && GameSettings.FindArg(args, "data-dir") == null;

        internal static UserSettings Effective() => Current.WithOverrides(GameSettings.Arg, GameSettings.Flag, Automated);

        /// <summary>
        /// A run that ends itself (self-test, bench, shot: <see cref="Boot.IsSelfEnding"/>) or loads a developer save.
        /// Such runs skip the opening unless --skip-intro=off; it is a run override, never saved.
        /// </summary>
        internal static bool Automated => _automated ??= IsAutomated(Environment.GetCommandLineArgs(), GameSettings.Int("devsave", 0));
        private static bool? _automated;
        internal static bool IsAutomated(string[] args, int devsave) => Boot.IsSelfEnding(args) || devsave > 0;
        internal static readonly int[] FrameLimits = { 30, 60, 90, 120, 144, 160, 240, -1 };
        internal static readonly int[] UnfocusedFrameLimits = { 15, 30, 60, 90, -1 };
        internal static readonly string[] VoiceLanguages = { "", "en", "jp" };
        private static readonly int[] LegacyCaps = { 30, 60, 90, 120, 144, 160, 240, -1 };
        private static readonly double[] LegacySpeeds = { 0.5, 1, 2, 4 };

        /// <summary>The game speeds the Game page's buttons and the speed hotkeys step through: the one list (the owner added
        /// ×1.5, 2026-12-04; ×3, ×12 and ×16, 2026-12-14, lane B318). The range a speed is kept in, the notices, the buttons'
        /// labels and a mod's request are made from it; the native clock takes the same range (a carried patch).</summary>
        internal static readonly double[] Speeds = { 0.25, 0.5, 1, 1.5, 2, 3, 4, 8, 12, 16 };
        /// <summary>The slowest and the fastest of <see cref="Speeds"/>: the range a saved or a requested speed is kept in.</summary>
        internal static double MinSpeed => Speeds[0];
        internal static double MaxSpeed => Speeds[Speeds.Length - 1];
        /// <summary>A speed as a number, without unneeded zeros ("0.25", "1.5", "16").</summary>
        internal static string SpeedNumber(double speed) => speed.ToString("0.##", CultureInfo.InvariantCulture);
        /// <summary>The Game page's label of a speed: "¼×" and "½×" for the two slowest, else the number and "×".</summary>
        internal static string SpeedLabel(double speed) => speed == 0.25 ? "¼×" : speed == 0.5 ? "½×" : SpeedNumber(speed) + "×";
        /// <summary>The Game page's button for each of <see cref="Speeds"/>, made once.</summary>
        internal static readonly string[] SpeedLabels = MakeSpeedTexts(SpeedLabel);
        /// <summary>The hotkeys' notice for each speed, made once (no formatting on a key press).</summary>
        internal static readonly string[] SpeedNotices = MakeSpeedTexts(speed => "Game speed ×" + SpeedNumber(speed));
        /// <summary>Why a speed a mod asks for is refused (<see cref="Modding.ModRuntime.RequestSpeed"/>): the range.</summary>
        internal static readonly string SpeedRangeNotice = "the speed must be from " + SpeedNumber(MinSpeed) + " to " + SpeedNumber(MaxSpeed);
        private static string[] MakeSpeedTexts(Func<double, string> text)
        {
            var texts = new string[Speeds.Length];
            for (int i = 0; i < Speeds.Length; i++) texts[i] = text(Speeds[i]);
            return texts;
        }
        /// <summary>The index of the speed nearest <paramref name="speed"/>, never -1: a value that is not one of them (a
        /// hand-edited file, <c>--speed=6</c>) loads to the nearest entry, and as far from two, the slower.</summary>
        internal static int SpeedIndex(double speed)
        {
            int best = 0;
            for (int i = 1; i < Speeds.Length; i++)
                if (Math.Abs(Speeds[i] - speed) < Math.Abs(Speeds[best] - speed)) best = i;
            return best;
        }
        /// <summary>One step slower (-1) or faster (+1) from the nearest listed speed; stays at either end.</summary>
        internal static int StepSpeed(double speed, int direction) =>
            Math.Max(0, Math.Min(Speeds.Length - 1, SpeedIndex(speed) + Math.Sign(direction)));

        // Render scale 1 and no upscaler by default; AA defaults to Remastered's chosen mode (forced Off in Classic).
        public int FrameLimit = 160, Width, Height, WindowMode = -1, Monitor = -1, Upscaler = 2,
            AntiAliasing = (int)Looks.AntiAliasing.AntiAliasingSettings.DefaultMode;
        // lane B63: 1 once AntiAliasing is a working choice. A settings.json saved before has no such field (JsonUtility
        // writes every field, so those files all hold the dead row's AntiAliasing 0) and gets the default once on load.
        public int AntiAliasingVersion = 1;
        // lane B11 (viewport): Settings › Display › Cutscene width, the widest picture a cutscene shows on an ultrawide
        // window (0 16:9, 1 21:9, 2 Full; Viewport.CutsceneWidth). Command line: --cutscene-width=16:9|21:9|full.
        public int CutsceneWidth;
        // lane B84 (battle-hud): Settings › Display › UI layout, how wide the UI lays out on widescreen
        // (0 Full width = corners like build 060, 1 Wide HUD / 21:9 menus, 2 21:9 box, 3 16:9 box; UI.UiLayout).
        // Command line: --ui-layout=full|wide-hud|21:9|16:9 (alias --ui-width).
        public int UiLayout;
        // lane B182 (menus-2): the Settings page shown last (OptionsPanel.Categories index), opened again next time,
        // from the Esc menu or the title, this run and the next (owner 2026-12-09).
        public int SettingsPage;
        public bool VSync, Glow = true, SkipIntro, AutoHideCursor = true, ShowFps;
        public float RenderScale = 1f, Brightness = 1f, Master = 1f, Music = 1f, Effects = 1f, Voice = 1f, UiScale = 1f;
        // The audio page: Movies scales a replacement movie's own soundtrack; Background is the share of the volume
        // kept while the window is not focused. Each channel's mute keeps its level for unmuting.
        public float Movies = 1f, Background = 1f;
        public bool MuteMaster, MuteMusic, MuteEffects, MuteVoice, MuteMovies, MuteBackground;
        // lane B24 (audio-buses): "Music speed" and "Ambience speed" on the Audio page. False (the default, "Normal"):
        // the bus plays in real time at every game speed; true ("Game speed"): it follows the game, through the same
        // time-stretch as the voices. Command line: --music-speed=normal|game, --ambience-speed=normal|game.
        public bool MusicAtGameSpeed, AmbienceAtGameSpeed;
        // lane B356 (esc-music): "Music in the Esc menu" on the Audio page. False (the default, "Keeps playing"):
        // music and ambience keep playing under the Esc menu while voice, effects and movie pause; true ("Pauses"):
        // everything pauses. Command line: --esc-music=play|pause.
        public bool PauseMusicInEscMenu;
        public double Speed = 1;
        public string TextLanguage = "", VoiceLanguage = "";
        public int[] Keys = Array.Empty<int>(), PadButtons = Array.Empty<int>();
        // lane B54 (controls-extra): FFXU's own keys rebound on Settings › Controls (FfxuKeys); only the changed ones
        public FfxuKeyBinding[] FfxuKeyBindings = Array.Empty<FfxuKeyBinding>();
        // lane B359 (hold-repeat): Settings › Controls › "Menu repeat speed" (0 Normal, 1 Fast [default], 2 Fastest).
        // Command line: --menu-repeat=normal|fast|fastest.
        public int MenuRepeatSpeed = (int)Runtime.MenuRepeatSpeed.Fast;

        // Lane B67 (live-look): "Look: Remastered / Classic" on the Graphics page, also switched by F7 while playing
        // (Looks.LiveLook). False (the default): Remastered. --look=classic|remastered pins the look for a run.
        public bool ClassicLook;

        // Lane R1 (fx-remaster): recreated effects. "Effects: Classic / Remastered" (false: every effect the classic
        // way), then one switch per recreated effect. Read every frame, so a menu can flip them while playing.
        // Command line: --fx-remaster=false, --fx-pyreflies=false, --fx-footsteps=false. Not saved (as on ffxu-dev):
        // the command line sets them for the run.
        [NonSerialized] public bool RemasteredEffects = FxSwitch("fx-remaster"), RemasteredPyreflies = FxSwitch("fx-pyreflies"), RemasteredFootsteps = FxSwitch("fx-footsteps");
        private static bool FxSwitch(string name) => !bool.TryParse(GameSettings.Arg(name), out bool on) || on;

        // Lane R1b (pyreflies): "Pyreflies: Smoke / Classic" on the Graphics page. False (the default): a fiend's death
        // draws FFXU's Smoke pyreflies; true: the game's own. --look=classic keeps the game's own whatever this says;
        // --pyreflies=smoke|classic sets it for the run (Effects.Remaster.PyreflyLook).
        public bool ClassicPyreflies;

        // Lane R5 (ragdolls): "KO'd fighters: Ragdoll / Classic" on the Game page. Remastered only (--look=classic keeps
        // the game's own behaviour whatever this says). Command line: --ragdolls=on|off.
        public bool Ragdolls = true;
        // lane B43 (always-1x): "Flickering lights at normal speed" on the Game page. True (the default): the
        // animations on the always-1x list (AlwaysAtOne) play at 1x whatever the game speed. --always-1x=off for a run.
        public bool AlwaysAtOne = true;

        // Lane R6 (foliage): "Foliage: Off / Low / High" on the Graphics page. The Remastered look's wind, leaf shading
        // and generated grass (Looks.Foliage.FoliageRuntime); --look=classic keeps the game's own plants whatever this
        // says. Command line: --foliage=off|low|high (on = high).
        public Looks.Foliage.FoliageQuality Foliage = Looks.Foliage.FoliageQuality.High;

        // Lane R12 (kilika-woods): "Vines: Off / On" and "Path detail: Off / On" on the Graphics page. Remastered only
        // (--look=classic keeps both off); live-switchable (B67). Command line: --vines=on|off, --path-detail=on|off.
        public bool Vines = true;
        public bool PathDetail = true;

        // Lane R7 (shadows): "Shadows: Off / Low / High" on the Graphics page (0, 1, 2). Remastered only (--look=classic
        // draws none whatever this says). Command line: --shadows=off|low|high.
        public int Shadows = 2;

        // Lane B124 (ssao-normals): "Ambient occlusion: Off / On" on the Graphics page. Remastered only (--look=classic
        // forces URP's SSAO feature off whatever this says). Command line: --ao=on|off (alias --ssao=on|off).
        public bool AmbientOcclusion = Looks.AmbientOcclusion.AmbientOcclusionSettings.DefaultEnabled;

        // Lanes R8 and B93 (underwater): "Underwater: Clear / Atmospheric / Off" on the Graphics page. Off (the game's,
        // the default — the owner, 2026-12-15): under water the game's own overlay stays; Clear (On): the Remastered
        // look leaves it out and draws FFXU's own, clear in battle (Looks.Underwater) — opt-in; Atmospheric: a moodier
        // one, opt-in too. --look=classic keeps the game's overlay whatever this says. Command line:
        // --underwater=off|clear|atmospheric (on = clear).
        public Looks.Underwater.UnderwaterLook Underwater = Looks.Underwater.UnderwaterLook.Off;
        // 1 once Underwater defaulted to Off (the owner, 2026-12-15). A settings.json saved before it has no such field
        // (JsonUtility writes every field, so those files all hold the old default On) and gets Off once on load, like
        // MovieFrameGenVersion; Atmospheric was a real pick and stays.
        public int UnderwaterVersion = 1;

        // Lane R10 (falling-water): "Falling water: Classic / Remastered" on the Graphics page. Remastered (the default):
        // the Remastered look draws the game's falls smoothed (Looks.FallingWater); Classic keeps the game's own.
        // --look=classic keeps the game's falls whatever this says. Command line: --falling-water=classic|remastered.
        public Looks.FallingWater.FallingWaterLook FallingWater = Looks.FallingWater.FallingWaterLook.Remastered;

        // Lane R11 (water): "Water: Classic / Clear / Clear with reflections" on the Graphics page (the last by default):
        // in the Remastered look the game's water lets the floor show through by depth and shows real reflections
        // (Looks.Water); Classic keeps the game's water. --look=classic keeps it whatever this says. Command line:
        // --water=classic|clear|reflections. (Lane B127 removed R11's "Reflection quality" row: Low cost no less than
        // High; an old settings.json's WaterQuality is ignored.)
        public Looks.Water.WaterLook Water = Looks.Water.WaterLook.ClearReflections;

        // Lane B116 (hands-smooth): "Smooth hands: On / Off" (default On) and "High-detail field models"
        // (default Off) on the Graphics page. Remastered only (--look=classic keeps the game's meshes); live-switchable.
        // High-detail field models applies to field rooms only; battle always uses the normal battle models.
        // Command line: --smooth-hands=on|off, --high-detail-field-models=on|off.
        public bool SmoothHands = true;
        public bool HighDetailFieldModels;

        // Lane B302 (x2-models): Settings › Graphics › Character models ("Yuna: FFX / FFX-2", "Rikku: FFX / FFX-2").
        // Stored as outfit ids ("" = FFX default, "x2-gunner" / "x2-thief" = FFX-2 default outfits) so additional
        // dresspheres can be added later without changing the settings schema. Works in both Remastered and Classic.
        // Lane B439: Yuna also takes "wedding" (her wedding dress, FFX data: needs no FFX2_Data.vbf).
        // Command line: --x2-yuna[=on|off|ffx|x2|x2-gunner|wedding] (or --yuna-outfit=ffx|x2|wedding),
        // --x2-rikku[=on|off|ffx|x2|x2-thief].
        public string YunaModel = "";
        public string RikkuModel = "";

        // lane B14 (save-anywhere): Anywhere saves on or off (off: a pure run; hides Quick save, Keep as a save and the
        // quick save key, never the save list or Load), and how many quick saves rotate
        public bool AnywhereSaves = true;
        public int QuickSlots = 10;

        // lane B449 (auto-sale-marks): "Auto-mark gear for sale: On / Off" on the Game page. True (the default): gear marked
        // for sale is remembered by what it is, and gear like it is marked for sale as soon as it arrives in the
        // inventory, until the player unmarks one.
        public bool AutoMarkGear = true;

        // lane B16 (pickup-toasts): "Item pickups: Toast / Classic message" on the Game page. False (the default): what a
        // chest gives shows as a toast and the game's window is closed at once; true: the game's own window and wait.
        public bool ClassicPickups;

        // lane B98 (msg-skip): "Message skip: Fast (1/10) / Classic" on the Game page. False (the default, "Fast (1/10)"):
        // unvoiced field dialogue lines can be dismissed after 1/10 of the game's lock in game ticks with a 0.15 s
        // real-time floor; true ("Classic"): the game's own lock. Command line: --message-skip=fast|classic.
        public bool ClassicMessageSkip;

        // lane B248 (thunder-plains): "Lightning dodge: Player's speed / x1" on the Game page. False (the default): the
        // Thunder Plains' lightning dodge keeps the player's game speed (the owner, 2026-12-11); true: it runs at x1 like the
        // other mini-games. Command line: --lightning-dodge-1x=on|off.
        public bool LightningDodgeAtOne;

        // lane B33 (cloister-skip): "Cloister of Trials: Ask / Off" on the Game page. True (the default, "Ask"):
        // entering an unfinished Cloister of Trials offers to skip it; false ("Off"): no panel.
        // Command line: --cloister-skip=ask|off.
        public bool CloisterSkipAsk = true;

        // lane B39 (first-person-turn): "First person turns the leader" on the Controls page. True (the default): in the
        // First person camera the party leader, standing, turns to face where the view looks (Cameras.CameraModes).
        public bool FirstPersonTurnsLeader = true;

        // lane B70 (click-to-move): "Click to move" on the Controls page. True (the default): a left click or single
        // finger tap on the field floor walks over the walk mesh; clicking a talkable NPC/object walks into range,
        // faces it and confirms once. Command line: --click-to-move=on|off.
        public bool ClickToMove = true;

        // lane B12 (map): the minimap's settings (on or off, size, opacity, rotation, markers), for the Interface page
        public RoomMap.MapSettings Minimap = new();

        // lane R3 (caustic-glass): what shows behind the Esc menu (Glass, Blur or Dim) and the glass's look, for the
        // Interface page and the Developer page. Command line: --menu-background=, --menu-glass-polarity=, --menu-glass=.
        public Looks.MenuBackgroundSettings MenuBackground = new();

        // lane B45 (upscalers): GPU upscaler for movies and optionally the game when Render scale < 100%.
        // Command line: --upscaler=, --upscaler-sharpness=, --upscaler-variant=, --upscale-game.
        public Looks.Upscale.UpscaleSettings Upscale = new();

        // lane B60 (skip-fmv): "Skip FMV button" on the Graphics page. True (the default): shows a "Skip FMV" button
        // in the lower left while a movie plays (hidden until the mouse moves, then hidden again after sitting still).
        // Command line: --skip-fmv=on|off.
        public bool SkipFmvButton = true;

        // lane B344 (cutscene-skip-fast): "Skip cutscene button" on the Graphics page beside "Skip FMV button". True (the
        // default): a "Skip cutscene" button in the lower left over an in-engine cutscene that has run 4 s, shown while
        // the mouse moves; it starts the same skip as Ctrl+Shift+Right. Command line: --skip-cutscene-button=on|off.
        public bool SkipCutsceneButton = true;

        // lane B196 (aeon-tutorial): "Story tutorials: Show / Skip" on the Game page. True (the default, "Skip"): a story
        // tutorial (the game's tutorial controller, menu slot 0x16: the sphere grid, aeons, customize) is skipped as it
        // opens, leaving the state the tutorial leaves; false ("Show"): it plays, with a "Skip tutorial" button (End, L3).
        // Automated runs show them unless asked. Command line: --tutorial-skip=on|off.
        public bool AutoSkipTutorials = true;

        // lane B411 (auto-battle-results): "Skip battle results in auto battle: Off / On" on the Game page. True (the default):
        // while auto battle (F4) is on, the battle results go on by themselves (Confirm is tapped where the game waits for it);
        // a choice is never taken for the player. A run that ends itself or loads a developer save has it Off unless asked.
        // Command line: --auto-battle-results=on|off.
        public bool SkipResultsInAutoBattle = true;

        // lane B61 (background-power): "In the background: Full speed / Save power" on the Display page. False (the
        // default, Save power): minimized or hidden, Unity's frame runs at 10 Hz and draws one picture a second, and behind
        // another window it is capped at UnfocusedFrameLimit (BackgroundPower); the game, its sound and its clock never
        // slow unless PauseWhileMinimized is on. True: the player's frame limit always. Command line: --background=full|save.
        public bool BackgroundFullSpeed;
        // lane B81 (min-pause): "Pause while minimized: Off / On" (--minimized=pause|run) and "Frame limit when
        // unfocused" (--unfocused-fps=N|unlimited, default 30, -1 = Unlimited) on the Display page.
        public bool PauseWhileMinimized;
        public int UnfocusedFrameLimit = BackgroundPolicy.DefaultUnfocusedCap;

        // lane B62 (lua-mods): Settings › Mods. Mods: the Lua mod loader on or off (default on). EnabledMods and
        // DisabledMods: the player's choice per mod id, over the mod's own `enabled` in its mod.toml. --no-mods turns the
        // loader off for a run; automated runs (self-tests, benchmarks, developer saves, the sweep) run without mods unless
        // --mods or --selftest-mods asks for them (ModsForRun).
        public bool Mods = true;
        public string[] EnabledMods = Array.Empty<string>(), DisabledMods = Array.Empty<string>();

        // lane B290 (mod-actions): Settings › Mods › "Allow cheat mods". False (the default): no mod may call a
        // game-changing action (mod API 12 `ffxu.cheats`), even one whose mod.toml says `cheats = true`. Command line:
        // --allow-cheat-mods for one run.
        public bool AllowCheatMods;

        // lane B595 (mp-net): Settings › Mods › "Allow network mods". False (the default): no mod may open a network
        // link (mod API 56 `ffxu.net`), even one whose mod.toml says `net = true`. Command line: --allow-network-mods
        // for one run. NetworkRelay (Settings › Mods › "Multiplayer relay"): the relay those mods reach (tcp://, ws:// or
        // wss://); "" is the public one (NetAddress.PublicRelay). --net-relay=URL replaces it for one run. Only the player
        // sets either; a mod cannot name an address.
        public bool AllowNetworkMods;
        public string NetworkRelay = "";

        /// <summary>Lane B62: whether this run loads mods: never with <c>--no-mods</c>; always with <c>--mods</c> or
        /// <c>--selftest-mods</c>; otherwise the saved switch, except in an automated run.</summary>
        internal static bool ModsForRun(bool saved, Func<string, string> arg, Func<string, bool> flag, bool automated) =>
            !flag("no-mods") && (flag("mods") || flag("selftest-mods") || arg("selftest-mods") != null || !automated && saved);

        // lane B52 (battle-cameras): "Battle camera controls" on the Game page. False (the default): no toolbar in a
        // battle, and nothing of the battle's cameras is read or written. Command line: --battle-cameras=on|off.
        public bool BattleCameras;

        // Lane B528: there is no separate "Battle free camera" setting any more: F in a battle works whenever
        // "Battle camera controls" is on (the bar is the way back; --battle-free-camera=on|off still forces it
        // for a run). A settings.json saved before holds the old BattleFreeCamera field; it is simply unread.

        // lane B425 (ko-body): "Keep KO'd fighters in view" on the Game page. True (the default): while a KO'd fighter's
        // body lies out of frame and the battle shows its own idle shot, the camera steps back or widens (within limits)
        // to keep it in view (Cameras.KoFraming); a camera the game moves is never touched. Command line: --ko-framing=on|off.
        public bool KoFraming = true;

        // Settings › Game › "AP share". False (the default): vanilla FFX AP rules (only characters who took part in
        // battle receive AP). True: every eligible party member receives battle AP at the end of battle as if they
        // had participated. Command line: --ap-share=on|off (or --ap-share).
        public bool ApShare;

        // lane B281 (always-sensor): Settings › Game › "Sensor". False (the default): vanilla FFX Sensor rules
        // (needs a Sensor weapon or Valefor active). True: aiming at a single fiend behaves as if a party member
        // with Sensor is active (display-only; fiends hidden from Sensor still need Scan). Command line:
        // --always-sensor=on|off (or --always-sensor).
        public bool AlwaysSensor;

        // lane B283 (blitz-techcopy): Settings › Game › Blitzball › "Auto Tech Copy". False (the default): the game as
        // it was. True: FFXU presses Tech Copy's button for the player in the window's second half (the copy can still
        // fail; nothing is written to the game). Command line: --blitz-auto-techcopy=on|off (or --blitz-auto-techcopy).
        public bool BlitzAutoTechCopy;

        // lane B101 (dev-panel-scale): Settings › Developer › "Developer panel size" (0.75, 1.0, 1.25, 1.5; default 1.0).
        // Scales the F12 / Shift+F12 developer panel, F9 frame-time panel, and Shift+F9 frame-telemetry panel.
        // Command line: --dev-panel-scale=75%|100%|125%|150% (or 0.75..1.5).
        public float DeveloperPanelScale = DevPanelScale.DefaultMultiplier;

        // lane B433 (frame-telemetry): dragged top-left position of the Frame Telemetry panel (panel px; < 0 = default).
        public float TelemetryPanelX = -1f;
        public float TelemetryPanelY = -1f;

        // lane B107 / B121 (drops-3d / spoils-classic): Settings › Interface › "3D spoils". True (the default): battle
        // results show slowly turning 3D models for dropped equipment (weapons and armour) in both Remastered and
        // Classic. Command line: --spoils-3d=on|off (wins in both looks).
        public bool Spoils3D = true;

        // Settings › Interface › "Vanilla sphere grid bg". False (the default): the Sphere Grid shares the field
        // menu's blurred/glass backdrop seamlessly; true: draws FFX's deep-space cosmos background instead.
        // Command line: --vanilla-sphere-grid-bg=on|off.
        public bool VanillaSphereGridBackground;

        // lane B388 (sphere-grid-mouse): Sphere Grid Move & Sweep checkbox "Stop before a skipped node
        // (missing sphere)". True (the default since lane B398, the owner 2026-12-15): sweep halts before the
        // first node short of its spheres; false: sweep skips such nodes and continues. Command line:
        // --sphere-grid-stop-before-skip=on|off.
        public bool SphereGridStopBeforeSkip = true;
        // 1 once Stop before a skipped node defaulted to On (lane B398). A settings.json saved before it has no
        // such field, so those files all hold the old default Off, which gets On once on load, like
        // UnderwaterVersion; an Off picked after the change stays (the file then says version 1).
        public int SphereGridStopBeforeSkipVersion = 1;

        // lane B515 (sphere-grid-stats): Sphere Grid statistics panel open. False (the default):
        // collapsed; the view remembers the player's last open/closed choice.
        public bool SphereGridStatsOpen;

        // lane B184 (subtitle-look): Settings › Interface › "Subtitle background". False (the default): subtitles and the
        // game's other plateless lines are bold text with the stroke outside the glyph (lane B200), nothing behind them
        // (the owner, 2026-12-09). True: B154's soft dark band is drawn behind them again. The same in both looks
        // (lane B216; before it, Classic had neither the band nor the bold face).
        // Command line: --subtitle-background=on|off (MessageView.SubtitleBackgroundArg).
        public bool SubtitleBackground;

        // Interface › Subtitle speaker: Tinted, Badge (default since lane B498), Gold, Legacy.
        public int SubtitleNameStyle = UI.MessageView.SubtitleNameStyleDefault;
        // 1 once Badge became the default (lane B498). A settings.json saved before holds 0 (Tinted, the old default,
        // since JsonUtility writes every field), so a file from before that still holds it gets Badge once on load, like
        // SubtitleScaleVersion; any other value was the player's pick and stays, and Tinted chosen after the move stays
        // too (the file then says version 1).
        public int SubtitleNameStyleVersion = 1;

        // lane B282 (subtitle-scale): Settings › Interface › "Subtitle size" (0.5..2.0; default 1.4 = 140% since lane
        // B322, the owner 2026-12-14; 1.0 = 100% before it). Multiplied on top of Interface scale for subtitle windows
        // only (UI.SubtitleScale). Command line: --subtitle-scale=N (percent or factor).
        public float SubtitleScale = UI.SubtitleScale.Default;
        // 1 once the Subtitle size default became 140% (lane B322). A settings.json saved before it holds the old default
        // 100% (every save since B282 wrote it), and gets 140% once on load, like MovieFrameGenVersion; a value the
        // player picked stays, and 100% chosen after the move stays too (the file then says version 1).
        public int SubtitleScaleVersion = 1;

        // lane B217 (autosave-chocobo): Settings › Interface › "Autosave indicator" (0 Chocobo, 1 Text, 2 Off; default 0).
        // Command line: --autosave-indicator=chocobo|text|off.
        public int AutosaveIndicator;

        // lane B463b (airship-map-design, seam 4): Settings › Interface › "Airship map": the airship's destination screen
        // (0 the game's own list, 1 FFXU's board in the Glass look (default), 2 the board in the Minimal look; the board's
        // V key switches the two looks too). Command line: --airship-map=game|glass|minimal (AirshipMap.AirshipMapChoice).
        public int AirshipMapScreen = (int)AirshipMap.AirshipMapChoiceKind.Glass;

        // lane B119 (movie-fsr3): Settings › Graphics › Movies › "60 fps movies". On by default (the owner,
        // 2026-12-07: "fsr3 should be on by default for movies (60fps + upscaling)"); Remastered only (Classic always
        // plays the game's 30 fps exactly). Live AMD FSR 3 optical flow + frame interpolation at 720p before FSR 1
        // upscaling. Command line: --movie-fg=off|fsr3.
        public bool MovieFrameGen = true;
        // 1 once MovieFrameGen defaults to On. A settings.json saved before has no such field (JsonUtility writes every
        // field, so those files all hold the old default Off) and gets On once on load, like AntiAliasingVersion.
        public int MovieFrameGenVersion = 1;

        // 1 once the bundled Primer Helper mod is on by default (lane B396, the owner 2026-12-15). Esc › Mods stores only a
        // choice that differs from the mod's own default: before, Off was the default (never written) and On was written
        // to EnabledMods. A file saved before loses that now-redundant On entry once, so the new default shows; an
        // explicit DisabledMods entry stays. A player who had it off before is not told apart from one who never chose.
        public int ModDefaultsVersion = 1;
        private const string PrimerHelperId = "primer-helper";

        private static string[] WithoutMod(string[] list, string id)
        {
            if (list == null || Array.IndexOf(list, id) < 0) return list ?? Array.Empty<string>();
            var kept = new List<string>(list.Length);
            foreach (var x in list) if (x != id) kept.Add(x);
            return kept.ToArray();
        }

        /// <remarks>The opening plays by default in every build (the owner, 2026-12-04); a saved value still wins.</remarks>
        public static UserSettings Load(string directory)
        {
            var settings = new UserSettings();
            string path = Path.Combine(directory, "settings.json");
            string legacyPath = Path.Combine(directory, "ui-settings.json");
            try
            {
                if (_held != null || File.Exists(path))
                {
                    settings.AntiAliasingVersion = 0;
                    settings.MovieFrameGenVersion = 0;
                    settings.SphereGridStopBeforeSkipVersion = 0;
                    settings.SubtitleScaleVersion = 0;
                    settings.SubtitleNameStyleVersion = 0;
                    settings.UnderwaterVersion = 0;
                    settings.ModDefaultsVersion = 0;
                    JsonUtility.FromJsonOverwrite(_held ?? File.ReadAllText(path), settings);
                    if (settings.AntiAliasingVersion < 1)
                    {
                        // lane B63: the row did nothing before, so a saved value was never a choice.
                        settings.AntiAliasing = (int)Looks.AntiAliasing.AntiAliasingSettings.DefaultMode;
                        settings.AntiAliasingVersion = 1;
                    }
                    if (settings.MovieFrameGenVersion < 1)
                    {
                        // A file from before the default changed: Off was the old default, so give it the new one once.
                        settings.MovieFrameGen = true;
                        settings.MovieFrameGenVersion = 1;
                    }
                    if (settings.SubtitleScaleVersion < 1)
                    {
                        // A file from before the default changed (lane B322): 100% was the old default, so a file that still
                        // holds it gets the new one once. Any other value was the player's pick and stays.
                        if (Math.Abs(settings.SubtitleScale - UI.SubtitleScale.Unscaled) <= 1e-4f)
                            settings.SubtitleScale = UI.SubtitleScale.Default;
                        settings.SubtitleScaleVersion = 1;
                    }
                    if (settings.SubtitleNameStyleVersion < 1)
                    {
                        // A file from before the default changed (lane B498): 0 (Tinted) was the old default, so a file
                        // that still holds it gets the new default once. Any other value was the player's pick and stays.
                        if (settings.SubtitleNameStyle == 0)
                            settings.SubtitleNameStyle = UI.MessageView.SubtitleNameStyleDefault;
                        settings.SubtitleNameStyleVersion = 1;
                    }
                    if (settings.UnderwaterVersion < 1)
                    {
                        // A file from before the default changed (the owner, 2026-12-15): On (Clear) was the old default,
                        // so a file that still holds it gets the new one once. Atmospheric was a real pick and stays.
                        if (settings.Underwater == Looks.Underwater.UnderwaterLook.On)
                            settings.Underwater = Looks.Underwater.UnderwaterLook.Off;
                        settings.UnderwaterVersion = 1;
                    }
                    if (settings.ModDefaultsVersion < 1)
                    {
                        // lane B396: Primer Helper became on by default. Its On entry (written against the old Off
                        // default) is now the default and goes once, as Esc › Mods would write it; an Off entry stays.
                        settings.EnabledMods = WithoutMod(settings.EnabledMods, PrimerHelperId);
                        settings.ModDefaultsVersion = 1;
                    }
                    if (settings.SphereGridStopBeforeSkipVersion < 1)
                    {
                        // A file from before the default changed (lane B398): Off was the old default, so a file that
                        // still holds it gets the new one once. An Off picked after the change stays (the file says 1).
                        settings.SphereGridStopBeforeSkip = true;
                        settings.SphereGridStopBeforeSkipVersion = 1;
                    }
                }
                else if (File.Exists(legacyPath))
                {
                    var legacy = new Legacy();
                    JsonUtility.FromJsonOverwrite(File.ReadAllText(legacyPath), legacy);
                    settings.FrameLimit = LegacyCaps[Mathf.Clamp(legacy.Cap, 0, LegacyCaps.Length - 1)];
                    settings.Speed = LegacySpeeds[Mathf.Clamp(legacy.Speed, 0, LegacySpeeds.Length - 1)];
                    settings.Glow = legacy.Glow;
                    settings.SkipIntro = legacy.SkipIntro;
                    settings.Save(directory);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            { Debug.LogWarning($"ffx: could not read settings ({e.GetType().Name})"); }
            settings.Clamp();
            return settings;
        }

        public void Save(string directory)
        {
#if UNITY_EDITOR
            GuardTestSave(directory);
#endif
            Clamp();
            if (HoldsFile)
            {
                if (_held == null) Debug.Log("ffx: settings: this check's changes stay in memory, settings.json is not written");
                _held = JsonUtility.ToJson(this, true);
                return;
            }
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "settings.json");
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(this, true));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }

#if UNITY_EDITOR
        /// <summary>
        /// Under the EditMode test runner (the assembly fixture sets <see cref="RealDataGuard"/>), a save must stay in a
        /// temp folder. A test that reaches the real settings is the bug this lane fixed; fail loudly instead.
        /// </summary>
        private static void GuardTestSave(string directory)
        {
            if (!RealDataGuard) return;
            if (!Paths.IsTemporary(Paths.Data))
                throw new InvalidOperationException(
                    "ffx: a test tried to save settings while Paths.Data is not a temp folder (" + Paths.Data + ")");
            if (!string.IsNullOrWhiteSpace(directory) && Paths.IsInside(directory, Paths.RealData))
                throw new InvalidOperationException(
                    "ffx: a test tried to write the machine's real data folder (" + Paths.RealData + ")");
            if (!Paths.IsTemporary(directory))
                throw new InvalidOperationException(
                    "ffx: a test tried to save settings outside a temp folder (" + directory + ")");
        }
#endif

        public UserSettings WithOverrides(Func<string, string> arg, Func<string, bool> flag, bool automated = false)
        {
            var run = (UserSettings)MemberwiseClone();
            run.Keys = (int[])Keys.Clone();
            run.PadButtons = (int[])PadButtons.Clone();
            run.FfxuKeyBindings = (FfxuKeyBinding[])FfxuKeyBindings.Clone();
            run.EnabledMods = (string[])EnabledMods.Clone(); // lane B62
            run.DisabledMods = (string[])DisabledMods.Clone();
            run.AllowCheatMods = AllowCheatMods || flag("allow-cheat-mods"); // lane B290
            run.AllowNetworkMods = AllowNetworkMods || flag("allow-network-mods"); // lane B595
            run.Speed = Number(arg("speed"), Speed);
            run.TextLanguage = LanguageOverride(arg("language"), TextLanguage, GameSettings.GameLanguages);
            run.VoiceLanguage = LanguageOverride(arg("voice-language"), VoiceLanguage, VoiceLanguages);
            run.FrameLimit = Integer(arg("frame-limit"), FrameLimit);
            run.RenderScale = (float)Number(arg("render-scale"), RenderScale);
            run.Master = flag("mute") ? 0 : (float)Number(arg("master-volume"), Master);
            run.VSync = Switch(arg("vsync"), VSync);
            run.Ragdolls = Switch(arg("ragdolls"), Ragdolls);
            run.Shadows = (int)Looks.ShadowRule.Parse(arg("shadows"), (Looks.ShadowLevel)Shadows);
            run.AmbientOcclusion = Looks.AmbientOcclusion.AmbientOcclusionSettings.Parse(arg("ao") ?? arg("ssao"), AmbientOcclusion);
            run.SmoothHands = Looks.ModelDetail.ModelDetailSettings.ParseSwitch(arg("smooth-hands"))
                ?? Looks.ModelDetail.ModelDetailSettings.ParseSmoothModeSwitch(arg("model-smooth"))
                ?? SmoothHands;
            run.HighDetailFieldModels = Looks.ModelDetail.ModelDetailSettings.ParseSwitch(arg("high-detail-field-models"))
                ?? Looks.ModelDetail.ModelDetailSettings.ParseSwitch(arg("high-poly-models"))
                ?? (flag("high-detail-field-models") || flag("high-poly-models") ? true : HighDetailFieldModels);
            run.YunaModel = Looks.ModelDetail.ModelDetailSettings.ResolveYunaOverride(arg("yuna-outfit") ?? arg("x2-yuna"), flag("x2-yuna"))
                ?? YunaModel;
            run.RikkuModel = Looks.ModelDetail.ModelDetailSettings.ResolveRikkuOverride(arg("x2-rikku"), flag("x2-rikku"))
                ?? RikkuModel;
            run.AntiAliasing = (int)Looks.AntiAliasing.AntiAliasingSettings.Parse(
                arg("aa"), (Looks.AntiAliasing.AntiAliasingMode)Looks.AntiAliasing.AntiAliasingSettings.Clamp(AntiAliasing));
            run.CloisterSkipAsk = UI.Cloister.CloisterRules.ParseSetting(arg("cloister-skip")) ?? CloisterSkipAsk;
            run.ClassicMessageSkip = UI.MessageSkip.ParseClassic(arg("message-skip")) ?? ClassicMessageSkip;
            run.LightningDodgeAtOne = Switch(arg("lightning-dodge-1x"), LightningDodgeAtOne);
            run.MusicAtGameSpeed = BusSpeed(arg("music-speed"), MusicAtGameSpeed);
            run.AmbienceAtGameSpeed = BusSpeed(arg("ambience-speed"), AmbienceAtGameSpeed);
            run.PauseMusicInEscMenu = ParsePauseMusicInEscMenu(arg("esc-music")) ?? PauseMusicInEscMenu;
            run.SkipIntro = flag("skip-opening") || Switch(arg("skip-intro"), automated || SkipIntro);
            run.SkipFmvButton = Switch(arg("skip-fmv"), SkipFmvButton);
            run.SkipCutsceneButton = Switch(arg("skip-cutscene-button"), SkipCutsceneButton);
            run.AutoSkipTutorials = Switch(arg("tutorial-skip"), !automated && AutoSkipTutorials);
            run.SkipResultsInAutoBattle = Switch(arg("auto-battle-results"), !automated && SkipResultsInAutoBattle);
            run.BackgroundFullSpeed = BackgroundPolicy.ParseFullSpeed(arg("background")) ?? BackgroundFullSpeed;
            run.PauseWhileMinimized = BackgroundPolicy.ParsePauseMinimized(arg("minimized")) ?? PauseWhileMinimized;
            run.UnfocusedFrameLimit = BackgroundPolicy.ParseUnfocusedFps(arg("unfocused-fps")) ?? UnfocusedFrameLimit;
            run.BattleCameras = Switch(arg("battle-cameras"), BattleCameras);
            run.KoFraming = Switch(arg("ko-framing"), KoFraming);
            run.ApShare = UI.ApShare.ResolveOverride(arg("ap-share"), flag("ap-share")) ?? ApShare;
            run.AlwaysSensor = UI.AlwaysSensor.ResolveOverride(arg("always-sensor"), flag("always-sensor")) ?? AlwaysSensor;
            run.BlitzAutoTechCopy = UI.Blitz.BlitzAutoTechCopy.ResolveOverride(arg(UI.Blitz.BlitzAutoTechCopy.ArgName),
                flag(UI.Blitz.BlitzAutoTechCopy.ArgName)) ?? BlitzAutoTechCopy;
            run.ClickToMove = Switch(arg("click-to-move"), ClickToMove);
            if (MenuRepeat.Parse(arg("menu-repeat")) is { } repeatSpeed) run.MenuRepeatSpeed = (int)repeatSpeed;
            run.Spoils3D = Switch(arg("spoils-3d"), Spoils3D);
            run.VanillaSphereGridBackground = Switch(arg("vanilla-sphere-grid-bg"), VanillaSphereGridBackground);
            run.SphereGridStopBeforeSkip = Switch(arg("sphere-grid-stop-before-skip"), SphereGridStopBeforeSkip);
            if (Looks.FrameGen.MovieFrameGenSettings.ParseOverride(arg("movie-fg")) is { } movieFg)
                run.MovieFrameGen = movieFg != Looks.FrameGen.MovieFrameGenMode.Off;
            run.MenuBackground = MenuBackground.WithOverrides(arg);
            run.Upscale = (Upscale ?? new Looks.Upscale.UpscaleSettings()).WithOverrides(arg, flag);
            if (Viewport.ParseCutsceneWidth(arg("cutscene-width")) is { } cap) run.CutsceneWidth = (int)cap;
            if (UI.SafeArea.ParseLayout(arg("ui-layout") ?? arg("ui-width")) is { } uiLayout) run.UiLayout = (int)uiLayout;
            if (UI.AutosaveChocobo.ParseMode(arg("autosave-indicator")) is { } autosaveMode) run.AutosaveIndicator = (int)autosaveMode;
            if (AirshipMap.AirshipMapChoice.Parse(arg(AirshipMap.AirshipMapChoice.ArgName)) is { } airshipLook) run.AirshipMapScreen = (int)airshipLook;
            if (DevPanelScale.ParseMultiplier(arg("dev-panel-scale")) is { } devScale) run.DeveloperPanelScale = devScale;
            if (UI.SubtitleScale.Parse(arg("subtitle-scale")) is { } subScale) run.SubtitleScale = subScale;
            run.Clamp();
            return run;
        }

        private static double Number(string value, double fallback) => double.TryParse(value, NumberStyles.Float,
            CultureInfo.InvariantCulture, out double parsed) && !double.IsNaN(parsed) && !double.IsInfinity(parsed) ? parsed : fallback;
        private static int Integer(string value, int fallback) => int.TryParse(value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;
        /// <summary>A bus speed override: "game" follows the game's speed, "normal" plays in real time (1×).</summary>
        internal static bool BusSpeed(string value, bool fallback) =>
            value?.ToLowerInvariant() switch { "game" => true, "normal" or "1" or "1x" => false, _ => fallback };
        /// <summary>Lane B356: <c>--esc-music=play|pause</c> (true pauses music in the Esc menu; false keeps playing; null unknown/absent).</summary>
        internal static bool? ParsePauseMusicInEscMenu(string value) => value?.Trim().ToLowerInvariant() switch
        {
            "pause" or "pauses" or "paused" or "stop" or "off" or "false" => true,
            "play" or "plays" or "keep" or "keeps" or "on" or "true" => false,
            _ => null,
        };
        internal static bool Switch(string value, bool fallback) =>
            value is "on" or "On" or "ON" ? true : value is "off" or "Off" or "OFF" ? false : bool.TryParse(value, out bool parsed) ? parsed : fallback;
        private static string LanguageOverride(string value, string fallback, string[] allowed)
        {
            string code = value?.ToLowerInvariant();
            return code != null && Array.IndexOf(allowed, code) >= 0 ? code : fallback;
        }
        private static float Bounded(float value, float min, float max, float fallback = 1) =>
            float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);

        private void Clamp()
        {
            if (Array.IndexOf(FrameLimits, FrameLimit) < 0) FrameLimit = 160;
            if (UnfocusedFrameLimit != -1 && (UnfocusedFrameLimit < 1 || UnfocusedFrameLimit > 1000))
                UnfocusedFrameLimit = BackgroundPolicy.DefaultUnfocusedCap;
            if (Width < 320 || Height < 240 || Width > 16384 || Height > 16384) Width = Height = 0;
            WindowMode = Mathf.Clamp(WindowMode, -1, 2);
            Monitor = Mathf.Clamp(Monitor, -1, 63);
            Upscaler = Mathf.Clamp(Upscaler, 0, 2);
            AntiAliasing = Looks.AntiAliasing.AntiAliasingSettings.Clamp(AntiAliasing);
            Speed = double.IsNaN(Speed) || double.IsInfinity(Speed) ? 1 : Math.Max(MinSpeed, Math.Min(MaxSpeed, Speed));
            RenderScale = Bounded(RenderScale, 0.5f, 1);
            Brightness = Bounded(Brightness, 0.5f, 1.5f);
            Master = Bounded(Master, 0, 1);
            Music = Bounded(Music, 0, 1);
            Effects = Bounded(Effects, 0, 1);
            Voice = Bounded(Voice, 0, 1);
            Movies = Bounded(Movies, 0, 1);
            Background = Bounded(Background, 0, 1);
            UiScale = UI.InterfaceScale.Clamp(UiScale); // lane B280: 5%-162% kept; each window draws its own range
            SubtitleScale = UI.SubtitleScale.Clamp(SubtitleScale); // lane B282: 50%-200%
            DeveloperPanelScale = DevPanelScale.ClampMultiplier(DeveloperPanelScale);
            if (!float.IsFinite(TelemetryPanelX)) TelemetryPanelX = -1f;
            if (!float.IsFinite(TelemetryPanelY)) TelemetryPanelY = -1f;
            QuickSlots = Mathf.Clamp(QuickSlots, 1, 99);
            Shadows = Mathf.Clamp(Shadows, 0, 2);
            if (Underwater < Looks.Underwater.UnderwaterLook.Off || Underwater > Looks.Underwater.UnderwaterLook.Atmospheric)
                Underwater = Looks.Underwater.UnderwaterLook.Off;
            if (Water < Looks.Water.WaterLook.Classic || Water > Looks.Water.WaterLook.ClearReflections)
                Water = Looks.Water.WaterLook.ClearReflections;
            CutsceneWidth = Mathf.Clamp(CutsceneWidth, 0, 2);
            MenuRepeatSpeed = (int)MenuRepeat.Clamp(MenuRepeatSpeed);
            UiLayout = Mathf.Clamp(UiLayout, 0, UI.SafeArea.LayoutNames.Length - 1);
            AutosaveIndicator = (int)UI.AutosaveChocobo.ClampMode(AutosaveIndicator);
            AirshipMapScreen = (int)AirshipMap.AirshipMapChoice.Clamp(AirshipMapScreen);
            TextLanguage = LanguageOverride(TextLanguage, "", GameSettings.GameLanguages);
            VoiceLanguage = LanguageOverride(VoiceLanguage, "", VoiceLanguages);
            YunaModel = Looks.ModelDetail.ModelDetailSettings.NormalizeYunaOutfit(YunaModel);
            RikkuModel = Looks.ModelDetail.ModelDetailSettings.NormalizeRikkuOutfit(RikkuModel);
            Keys ??= Array.Empty<int>();
            PadButtons ??= Array.Empty<int>();
            FfxuKeyBindings ??= Array.Empty<FfxuKeyBinding>();
            EnabledMods ??= Array.Empty<string>(); // lane B62
            DisabledMods ??= Array.Empty<string>();
            Minimap ??= new RoomMap.MapSettings();
            Minimap.Clamp();
            MenuBackground ??= new Looks.MenuBackgroundSettings();
            MenuBackground.Clamp();
            Upscale ??= new Looks.Upscale.UpscaleSettings();
            Upscale.Clamp();
        }

        [Serializable]
        private sealed class Legacy
        {
            public int Cap = 1, Speed = 1;
            public bool Glow = true, SkipIntro;
        }
    }
}
