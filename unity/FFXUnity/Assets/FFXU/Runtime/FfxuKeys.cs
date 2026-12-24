// FFXU (lane B54, controls-extra): FFXU's own keys in one table, rebindable on Settings › Controls.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>FFXU's own actions (not the game's), in the order the Controls page lists them.</summary>
    internal enum FfxuAction
    {
        QuickSave, Settings, SpeedDown, SpeedUp, FpsHud, RoomMap, CameraNext, SoundReplacements, SkipMovie,
        CameraLock, OwnConfirm, OwnCancel, OwnMenu, MoveForward, MoveLeft, MoveBack, MoveRight, FreeDown, FreeUp,
        Menu, OperationsMenu, SpeedChord, SkipScene, ClickToMove, FrameTimes, DeveloperPanel, DebugLauncher,
        LookToggle,
        // lane B111 (pause-info): the in-game bug report's box
        BugReport,
        // lane B155 (f11-movie-fill): toggle between windowed and borderless fullscreen
        Fullscreen,
        // lane B391 (equip-marks): cycle equipment mark on Equip page / sell marked gear in Shop sell list
        EquipMark,
        // lane B431 (ability-unlearn): a mod's action on Triangle › Abilities (the Ability Curator's Unlearn)
        AbilityAction,
        // lane B497 (free-cam-keys): the free camera on and off (the field), its controls in a battle; the game held or not in Free
        FreeCamera, PauseGame,
    }

    /// <summary>
    /// When an action's key is FFXU's. <see cref="Always"/>: always, and the game never gets it. <see cref="OwnModes"/>:
    /// in Third and First person only. <see cref="Free"/>: in the Free camera only. <see cref="Cameras"/>: in Third,
    /// First and Free. <see cref="EquipMenu"/>: in the Equipment page and weapon-shop Sell list only (so its default Z
    /// may share the game's Square key outside those menus). <see cref="AbilitiesMenu"/>: on Triangle › Abilities only, the
    /// same way (lane B431). A camera key takes over a game key only in its modes (WASD
    /// walk there though S and D are the game's L1 and R1, and Q is the game's PC button 39), so camera keys never
    /// conflict with the game's actions.
    /// </summary>
    internal enum FfxuScope { Always, OwnModes, Free, Cameras, EquipMenu, AbilitiesMenu }

    internal sealed class FfxuKeyInfo
    {
        internal FfxuAction Action;
        /// <summary>The id kept in settings.json and taken by <c>--bind=</c>.</summary>
        internal string Id = "";
        internal string Label = "";
        internal Key Default;
        internal FfxuScope Scope;
        /// <summary>The pad button that does the same today (shown, not rebindable), or null.</summary>
        internal string? Pad;
        /// <summary>False: the key is fixed, and <see cref="Fixed"/> says how it is pressed.</summary>
        internal bool Rebindable = true;
        /// <summary>The key never reaches the game (true for every <see cref="FfxuScope.Always"/> key but a movie's skip,
        /// which the game reads too).</summary>
        internal bool Withheld;
        internal string? Fixed;
    }

    /// <summary>One saved rebind (settings.json): the action's id and the Input System's name of its key.</summary>
    [Serializable]
    public sealed class FfxuKeyBinding
    {
        public string Id = "", Key = "";
    }

    /// <summary>
    /// A key one of FFXU's screens reads for itself (lane B569): not through an <see cref="FfxuAction"/> or a game
    /// action, but straight from the keyboard while that screen is up. <see cref="Screen"/> names the screen and
    /// <see cref="Use"/> what the key does there.
    /// </summary>
    internal sealed class ScreenKeyInfo
    {
        internal Key Key;
        internal string Screen = "", Use = "";
    }

    /// <summary>
    /// FFXU's own keys: the table (<see cref="Table"/>), the player's rebinds (<see cref="UserSettings.FfxuKeyBindings"/>, plus
    /// a run's <c>--bind=id:Key,...</c>), the lookups the views read them through (<see cref="Pressed"/>,
    /// <see cref="Held"/>), the keys withheld from the game (<see cref="Withheld"/>) and the conflict rule shared with the
    /// game's bindings (<see cref="Conflict"/>, <see cref="GameConflict"/>).
    /// <para>Fixed: Esc (the way back from every screen, this one included), the operations menu's <c>\</c> key, the
    /// Ctrl+Shift chords (speed and the scene skip: chords of the game's arrows), and the developer keys F9, F12 and
    /// <c>~</c> (developer tools, kept where the developer docs and habits have them; <c>~</c> is the debug launcher,
    /// lane B44).</para>
    /// </summary>
    internal static class FfxuKeys
    {
        internal static readonly FfxuKeyInfo[] Table =
        {
            Always(FfxuAction.QuickSave, "quick-save", "Quick save", Key.F6),
            Always(FfxuAction.Settings, "settings", "Settings", Key.F10),
            Always(FfxuAction.SpeedDown, "speed-down", "Game speed down", Key.LeftBracket),
            Always(FfxuAction.SpeedUp, "speed-up", "Game speed up", Key.RightBracket),
            Always(FfxuAction.FpsHud, "fps", "FPS display", Key.Minus),
            Always(FfxuAction.RoomMap, "room-map", "Room map", Key.M, "R3"),
            // lane B52 (battle-cameras): step the battle's cameras while its toolbar is on; L3 steps the same way. The
            // game's default table binds nothing to . (DIK 0x34), so it is never the command window's.
            Always(FfxuAction.CameraNext, "camera-next", "Battle camera: next", Key.Period, "L3"),
            Always(FfxuAction.SoundReplacements, "sound-replacements", "Sound replacements", Key.F8),
            new FfxuKeyInfo { Action = FfxuAction.SkipMovie, Id = "skip-movie", Label = "Skip a movie", Default = Key.End },
            Camera(FfxuAction.CameraLock, "camera-lock", "Camera lock", Key.Tab, FfxuScope.OwnModes),
            Camera(FfxuAction.OwnConfirm, "own-confirm", "Confirm (own cameras)", Key.E, FfxuScope.OwnModes),
            Camera(FfxuAction.OwnCancel, "own-cancel", "Cancel (own cameras)", Key.Q, FfxuScope.OwnModes),
            Camera(FfxuAction.OwnMenu, "own-menu", "Field menu (own cameras)", Key.R, FfxuScope.OwnModes),
            Camera(FfxuAction.MoveForward, "move-forward", "Walk / fly forward", Key.W, FfxuScope.Cameras),
            Camera(FfxuAction.MoveLeft, "move-left", "Walk / fly left", Key.A, FfxuScope.Cameras),
            Camera(FfxuAction.MoveBack, "move-back", "Walk / fly back", Key.S, FfxuScope.Cameras),
            Camera(FfxuAction.MoveRight, "move-right", "Walk / fly right", Key.D, FfxuScope.Cameras),
            Camera(FfxuAction.FreeDown, "free-down", "Free camera down", Key.Q, FfxuScope.Free),
            Camera(FfxuAction.FreeUp, "free-up", "Free camera up", Key.E, FfxuScope.Free),
            Fixed(FfxuAction.Menu, "menu", "Menu", Key.Escape, "Esc", "Select"),
            Fixed(FfxuAction.OperationsMenu, "operations", "Operations menu", Key.Backslash, "\\"),
            Fixed(FfxuAction.SpeedChord, "speed-chord", "Game speed", Key.None, "Ctrl+Shift+↑ ↓"),
            Fixed(FfxuAction.SkipScene, "skip-scene", "Skip a scene", Key.None, "Ctrl+Shift+→"),
            Fixed(FfxuAction.ClickToMove, "click-to-move", "Click to move / talk", Key.None, "Left click · Tap"),
            Fixed(FfxuAction.FrameTimes, "frame-times", "Frame times / telemetry (developer)", Key.F9, "F9 · Shift+F9"),
            Fixed(FfxuAction.DeveloperPanel, "developer", "Developer panel", Key.F12, "F12 · Shift+F12"),
            // lane B44: the debug launcher (dev builds). DIK 0x29: the game's default table binds nothing to it.
            Fixed(FfxuAction.DebugLauncher, "debug-launcher", "Debug launcher (developer)", Key.Backquote, "~"),
            // lane B67 (live-look): gd-ffx's Remaster key; Settings › Graphics › Look is the same switch
            Fixed(FfxuAction.LookToggle, "look", "Classic / Remastered look", Key.F7, "F7"),
            // lane B111 (pause-info): the bug report's box. Insert: no action of the game's default table, no FFXU key, and no
            // desktop screenshot on it (Print Screen is the desktops' own)
            Always(FfxuAction.BugReport, "bug-report", "Bug report", Key.Insert),
            // lane B155 (f11-movie-fill): gd-ffx's Fullscreen key; toggles windowed <-> borderless fullscreen everywhere
            Fixed(FfxuAction.Fullscreen, "fullscreen", "Fullscreen", Key.F11, "F11"),
            // lane B391 (equip-marks): cycle gear mark (none -> for sale -> favourite) on Equip page / sell marked in shop
            new FfxuKeyInfo { Action = FfxuAction.EquipMark, Id = "equip-mark", Label = "Mark gear / sell marked", Default = Key.Z, Scope = FfxuScope.EquipMenu, Pad = "West" },
            // lane B431 (ability-unlearn): a mod's action on Triangle › Abilities (Unlearn, with a confirm press); the
            // game reads nothing on Square there either
            new FfxuKeyInfo { Action = FfxuAction.AbilityAction, Id = "ability-action", Label = "Abilities page: mod action (Unlearn)", Default = Key.Z, Scope = FfxuScope.AbilitiesMenu, Pad = "West" },
            // lane B497 (free-cam-keys): F turns the free camera on and off as the operations menu's Camera row does (in a
            // battle, with the battle camera controls on, it gives the camera's controls to the player and back; lane B528);
            // F (DIK 0x21) is in no action of the game's default table, so it is always FFXU's. P (DIK 0x19, also none of
            // the game's) pauses and resumes the game while Free is drawn (field or battle). F pauses the field
            // as it turns Free on, never a battle (owner, 2026-12-17).
            Always(FfxuAction.FreeCamera, "free-camera", "Free camera on / off", Key.F),
            Camera(FfxuAction.PauseGame, "pause-game", "Pause game (free camera)", Key.P, FfxuScope.Free),
        };

        private static FfxuKeyInfo Always(FfxuAction a, string id, string label, Key key, string? pad = null) =>
            new FfxuKeyInfo { Action = a, Id = id, Label = label, Default = key, Pad = pad, Withheld = true };
        private static FfxuKeyInfo Camera(FfxuAction a, string id, string label, Key key, FfxuScope scope) =>
            new FfxuKeyInfo { Action = a, Id = id, Label = label, Default = key, Scope = scope };
        private static FfxuKeyInfo Fixed(FfxuAction a, string id, string label, Key key, string shown, string? pad = null) =>
            new FfxuKeyInfo { Action = a, Id = id, Label = label, Default = key, Pad = pad, Rebindable = false,
                Withheld = key is Key.Escape or Key.Backslash or Key.F7 or Key.F9 or Key.F11 or Key.F12 or Key.Backquote, Fixed = shown };

        internal static FfxuKeyInfo Info(FfxuAction a) => Table[(int)a];

        /// <summary>Keys no rebind may take: the fixed ones (~ and F7, the look, included) and F11 (gd-ffx's Fullscreen key,
        /// still kept from the game).</summary>
        internal static bool Reserved(Key key) => key is Key.Escape or Key.Backslash or Key.F7 or Key.F9 or Key.F11 or Key.F12 or Key.Backquote;
        private static bool Modifier(Key key) => key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.LeftMeta or Key.RightMeta or Key.ContextMenu;
        /// <summary>Kept from the game whatever the table says (Escape, Backslash, gd-ffx's F7 and F11, F9, F12, ~).</summary>
        private static bool FixedWithheld(Key key) => key is Key.Escape or Key.Backslash or Key.F7 or Key.F9 or Key.F11 or Key.F12 or Key.Backquote;

        /// <summary>The game's keys outside the Controls page's actions, from its default table (F1-F4 the boosters, F5
        /// the HUD, A, Q, Home and End its PC buttons): a key FFXU withholds can't be one of them.</summary>
        private static readonly (int Scan, string Name)[] GameExtras =
        {
            (0x3b, "booster F1"), (0x3c, "booster F2"), (0x3d, "booster F3"), (0x3e, "booster F4"), (0x3f, "HUD (F5)"),
            (0x1e, "PC button A"), (0x10, "PC button Q"), (0xc7, "PC button Home"), (0xcf, "PC button End"),
        };

        private static bool Overlap(FfxuScope a, FfxuScope b) =>
            a == FfxuScope.Always || b == FfxuScope.Always || a == b
            || (!MenuScope(a) && !MenuScope(b) && (a == FfxuScope.Cameras || b == FfxuScope.Cameras));

        /// <summary>A scope of one game menu page (its keys are FFXU's only there, never in a camera mode).</summary>
        private static bool MenuScope(FfxuScope s) => s is FfxuScope.EquipMenu or FfxuScope.AbilitiesMenu;

        // ---- the bindings -------------------------------------------------------------------------------------------

        private static bool TryParseKey(string? raw, out Key key)
        {
            key = Key.None;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw!.Trim();
            return char.IsLetter(s[0]) && Enum.TryParse(s, true, out key) && key != Key.None && Enum.IsDefined(typeof(Key), key);
        }

        /// <summary>The key <paramref name="a"/> has with these settings (its default unless rebound; Key.None for a
        /// chord).</summary>
        internal static Key KeyOf(UserSettings prefs, FfxuAction a)
        {
            var info = Info(a);
            if (!info.Rebindable || prefs.FfxuKeyBindings == null) return info.Default;
            foreach (var b in prefs.FfxuKeyBindings)
                if (b != null && b.Id == info.Id && TryParseKey(b.Key, out Key key)) return key;
            return info.Default;
        }

        /// <summary>
        /// Who holds <paramref name="key"/> against binding <paramref name="a"/> to it, or null when it is free:
        /// a reserved key, a modifier, another FFXU action active at the same time, or (outside camera modes) one of
        /// the game's actions or keys.
        /// </summary>
        internal static string? Conflict(UserSettings prefs, FfxuAction a, Key key)
        {
            var info = Info(a);
            if (!info.Rebindable) return "fixed";
            if (key == Key.None || ScanCode.Of(key) is not int scan) return "not a key the game knows";
            if (Reserved(key)) return "reserved for FFXU (" + key + ")";
            if (Modifier(key)) return "a modifier (Ctrl, Shift, Alt) is part of a chord";
            if (ModKeys.Holder(key) is { } mod) return mod; // lane B91
            foreach (var other in Table)
                if (other.Action != a && Overlap(other.Scope, info.Scope) && KeyOf(prefs, other.Action) == key)
                    return "FFXU: " + other.Label;
            if (MenuScope(info.Scope)) return EquipMenuGameHolder(prefs, scan);
            if (info.Scope != FfxuScope.Always) return null;
            int ownExtra = !info.Withheld && ScanCode.Of(info.Default) is int def ? def : 0;
            return GameHolder(prefs, scan, ownExtra);
        }

        /// <summary>
        /// Lane B391: Gameplay actions active inside the Equipment page and Shop Sell list (navigation, Confirm,
        /// Cancel, L1/R1, Enter). Square (default Z) is unused there so it stays free for EquipMark. Triangle ›
        /// Abilities reads the same keys (lane B431), so its action shares the rule.
        /// </summary>
        private static string? EquipMenuGameHolder(UserSettings prefs, int scan)
        {
            if (scan is 0x1c or 0x9c) return "Gameplay: Confirm (Enter)";
            foreach (var (action, name) in GameInput.KeyActions)
            {
                if (action is not (0xc8 or 0xd0 or 0xcb or 0xcd or 0x2e or 0x2d or 0x1f or 0x20)) continue;
                if (GameInput.ControlOf(prefs, action, false) == scan) return "Gameplay: " + name;
            }
            return null;
        }

        /// <summary>The game's action or key on <paramref name="scan"/> (Gameplay: …), or null.</summary>
        private static string? GameHolder(UserSettings prefs, int scan, int skipExtra = 0)
        {
            foreach (var (action, name) in GameInput.KeyActions)
                if (GameInput.ControlOf(prefs, action, false) == scan) return "Gameplay: " + name;
            foreach (var (extra, name) in GameExtras)
                if (extra == scan && extra != skipExtra && GameInput.ActionOf(prefs, scan, false) == scan) return "the game's " + name;
            return null;
        }

        /// <summary>The FFXU action that holds <paramref name="scan"/> outside camera modes (so no game action may be
        /// bound to it), or null. Lane B520 item 2: the pause key counts too — while Free is drawn it is withheld
        /// from the game, so a game action bound to it would never read it there and would warn here.</summary>
        internal static string? GameConflict(UserSettings prefs, int scan)
        {
            foreach (var info in Table)
                if ((info.Scope == FfxuScope.Always || info.Action == FfxuAction.PauseGame) && info.Rebindable && ScanCode.Of(KeyOf(prefs, info.Action)) == scan) return "FFXU: " + info.Label;
            foreach (Key key in FixedKeys)
                if (ScanCode.Of(key) == scan) return "FFXU: reserved (" + key + ")";
            foreach (var e in ModKeys.Entries) // lane B91
                if (ScanCode.Of(e.Key) == scan) return $"mod {e.ModName}: {e.Label}";
            return null;
        }
        private static readonly Key[] FixedKeys = { Key.Escape, Key.Backslash, Key.F7, Key.F9, Key.F11, Key.F12, Key.Backquote };

        private static ScreenKeyInfo Screen(Key key, string screen, string use) =>
            new ScreenKeyInfo { Key = key, Screen = screen, Use = use };

        /// <summary>
        /// Lane B569: every key an FFXU screen reads for itself, so a mod's bind (<see cref="ModConflict"/>) never takes
        /// it. The owner's report of 2026-12-18: "[T] key doesn't work for grid stats". Smarter Autobattle had bound T
        /// (P is the free camera's), and the Sphere Grid, which gives its keys up when somebody else holds them, did.
        /// T and G were in no table, so a mod could take them. The rest of this file already refuses a key an FFXU
        /// action, a fixed key or a game key holds; this table is for keys a screen reads raw whatever else sits on
        /// them. With the default bindings that is the Sphere Grid's own shortcuts and the keys nobody else has; it
        /// also keeps a screen's key when the player moves the action that shares it by default (Tab is the menus'
        /// Toggle as well as Camera lock's default; R is the Status page's Rename as well as the field menu's in the
        /// own cameras; C, X, the arrows and the pages' WASD are read by FFXU's menus as the game's own keys are).
        /// The developer tools (Runtime/Debug) are left out on purpose: each holds the input while it is open and a
        /// mod's keys are silent under a capture, so none can clash with them there, and the bundled mods hold the
        /// letters they read (J, K).
        /// <c>ScreenKeyRuleTests</c> keeps the table equal to what the screens read, both ways: a key a view reads
        /// raw that is not here fails it (with every rebindable holder moved off its default), and so does an entry
        /// no view reads any more.
        /// </summary>
        internal static readonly ScreenKeyInfo[] ScreenKeys =
        {
            Screen(Key.T, "Sphere Grid", "Grid Stats"),
            Screen(Key.G, "Sphere Grid", "Auto-fill"),
            Screen(Key.NumpadPlus, "Sphere Grid", "zoom in"),
            Screen(Key.NumpadMinus, "Sphere Grid", "zoom out"),
            Screen(Key.Enter, "FFXU menus", "Confirm"),
            Screen(Key.NumpadEnter, "FFXU menus", "Confirm"),
            Screen(Key.Space, "FFXU menus", "Confirm / Apply"),
            Screen(Key.Backspace, "FFXU menus", "Back"),
            Screen(Key.C, "FFXU menus", "Confirm"),
            Screen(Key.X, "FFXU menus", "Cancel"),
            Screen(Key.UpArrow, "FFXU menus", "Move"),
            Screen(Key.DownArrow, "FFXU menus", "Move"),
            Screen(Key.LeftArrow, "FFXU menus", "Move"),
            Screen(Key.RightArrow, "FFXU menus", "Move"),
            Screen(Key.W, "FFXU menus", "Move"),
            Screen(Key.S, "FFXU menus", "Move"),
            Screen(Key.D, "FFXU menus", "Move"),
            Screen(Key.Tab, "FFXU menus", "Toggle"),
            Screen(Key.PageUp, "FFXU menus", "page up"),
            Screen(Key.PageDown, "FFXU menus", "page down"),
            Screen(Key.R, "Status page", "Rename"),
            Screen(Key.Digit1, "Airship list", "recent destination 1"),
            Screen(Key.Digit2, "Airship list", "recent destination 2"),
            Screen(Key.Digit3, "Airship list", "recent destination 3"),
            Screen(Key.Digit4, "Airship list", "recent destination 4"),
            Screen(Key.Digit5, "Airship list", "recent destination 5"),
            Screen(Key.Numpad1, "Airship list", "recent destination 1"),
            Screen(Key.Numpad2, "Airship list", "recent destination 2"),
            Screen(Key.Numpad3, "Airship list", "recent destination 3"),
            Screen(Key.Numpad4, "Airship list", "recent destination 4"),
            Screen(Key.Numpad5, "Airship list", "recent destination 5"),
            Screen(Key.V, "Airship list", "Switch"),
        };

        /// <summary>The FFXU screen that reads <paramref name="key"/> for itself ("FFXU: Sphere Grid (Grid Stats)"), or null.</summary>
        internal static string? ScreenHolder(Key key)
        {
            foreach (var s in ScreenKeys)
                if (s.Key == key) return "FFXU: " + s.Screen + " (" + s.Use + ")";
            return null;
        }

        /// <summary>
        /// Who holds <paramref name="key"/> against a mod's bind (<see cref="ModKeys"/>), or null when it is free:
        /// a reserved or fixed key, a modifier, any of FFXU's actions in any mode, a key one of FFXU's screens reads
        /// for itself (<see cref="ScreenKeys"/>), or one of the game's actions or keys. A mod takes only a key nobody uses.
        /// </summary>
        internal static string? ModConflict(UserSettings prefs, Key key) => HeldOutsideScreens(prefs, key) ?? ScreenHolder(key);

        /// <summary>
        /// An FFXU screen's own key (<see cref="ScreenKeys"/>) is the screen's while nobody else holds it: no fixed
        /// key or FFXU action (any mode; <see cref="HeldOutsideScreens"/>, the screen's own claim left out), no game
        /// action or key, and no mod's. A view that reads such a key asks this before it acts and before it names the
        /// key on screen (the Sphere Grid's T and G).
        /// </summary>
        internal static bool ScreenKeyFree(UserSettings prefs, Key key) =>
            HeldOutsideScreens(prefs, key) == null && ModKeys.Holder(key) == null;

        private static string? HeldOutsideScreens(UserSettings prefs, Key key)
        {
            if (Reserved(key) || FixedWithheld(key)) return "FFXU (reserved)";
            if (Modifier(key)) return "a modifier (Ctrl, Shift, Alt)";
            foreach (var info in Table)
                if (KeyOf(prefs, info.Action) == key) return "FFXU: " + info.Label;
            if (ScanCode.Of(key) is int scan)
            {
                if (GameHolder(prefs, scan) is { } game) return game;
                foreach (var (extra, name) in GameExtras) if (extra == scan) return "the game's " + name;
            }
            return null;
        }

        /// <summary>Binds <paramref name="a"/> to <paramref name="key"/> unless something holds it (then
        /// <paramref name="conflict"/> says what, and nothing changes).</summary>
        internal static bool Bind(UserSettings prefs, FfxuAction a, Key key, out string? conflict)
        {
            conflict = Conflict(prefs, a, key);
            if (conflict != null) return false;
            var info = Info(a);
            var list = new List<FfxuKeyBinding>();
            foreach (var b in prefs.FfxuKeyBindings ?? Array.Empty<FfxuKeyBinding>())
                if (b != null && b.Id != info.Id) list.Add(b);
            if (key != info.Default) list.Add(new FfxuKeyBinding { Id = info.Id, Key = key.ToString() });
            prefs.FfxuKeyBindings = list.ToArray();
            Changed();
            return true;
        }

        /// <summary>Every FFXU key back to its default, moving any displaced game action off a now-taken key.</summary>
        internal static void Reset(UserSettings prefs)
        {
            prefs.FfxuKeyBindings = Array.Empty<FfxuKeyBinding>();
            ModKeys.DropConflicts(prefs); // lane B91: drop mod keys that now clash with restored FFXU defaults
            for (int pass = 0; pass < GameInput.KeyActions.Length; pass++)
            {
                bool moved = false;
                foreach (var (action, _) in GameInput.KeyActions)
                {
                    int control = GameInput.ControlOf(prefs, action, false);
                    if (control != 0 && GameConflict(prefs, control) != null)
                    { GameInput.Bind(prefs, action, action, false); moved = true; }
                }
                if (!moved) break;
            }
            Changed();
        }

        /// <summary>Drops any saved FFXU rebinds that conflict (e.g. after resetting Gameplay to defaults).</summary>
        internal static void DropConflicts(UserSettings prefs)
        {
            if (prefs.FfxuKeyBindings != null && prefs.FfxuKeyBindings.Length > 0)
            {
                var list = new List<FfxuKeyBinding>(prefs.FfxuKeyBindings);
                bool removed;
                do
                {
                    removed = false;
                    prefs.FfxuKeyBindings = list.ToArray();
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        var b = list[i];
                        var info = b != null ? Array.Find(Table, t => t.Id == b.Id) : null;
                        if (info == null || !TryParseKey(b!.Key, out Key key) || Conflict(prefs, info.Action, key) != null)
                        { list.RemoveAt(i); removed = true; }
                    }
                } while (removed);
                prefs.FfxuKeyBindings = list.ToArray();
            }
            ModKeys.DropConflicts(prefs); // lane B91: drop mod keys that clash with restored Gameplay/FFXU defaults
            Changed();
        }

        /// <summary>The key's name for the Controls page (the layout's own name outside batch mode).</summary>
        internal static string KeyName(Key key)
        {
            if (key == Key.None) return "Unbound";
            if (!Application.isBatchMode && Keyboard.current is { } k)
            {
                string shown = k[key].displayName;
                if (!string.IsNullOrEmpty(shown)) return shown.Length == 1 ? shown.ToUpperInvariant() : shown;
            }
            return key switch
            {
                Key.LeftBracket => "[", Key.RightBracket => "]", Key.Minus => "-", Key.Equals => "=", Key.Backslash => "\\",
                Key.Semicolon => ";", Key.Quote => "'", Key.Comma => ",", Key.Period => ".", Key.Slash => "/", Key.Backquote => "`",
                _ => key.ToString(),
            };
        }

        /// <summary>What the Controls page shows for <paramref name="a"/>: its key, and its pad button where one exists.</summary>
        internal static string Shown(UserSettings prefs, FfxuAction a)
        {
            var info = Info(a);
            string keys = info.Fixed ?? KeyName(KeyOf(prefs, a));
            return info.Pad == null ? keys : keys + "  ·  " + info.Pad;
        }

        // ---- the run's lookups (cached until the bindings change) ---------------------------------------------------

        private static int _version;
        private static int _builtVersion = -1;
        private static UserSettings? _builtFor;
        private static readonly Key[] Resolved = new Key[Table.Length];
        private static readonly bool[] WithheldKeys = new bool[512];
        private static readonly int[] ModeActions = new int[256];
        private static (string Id, Key Key)[]? _runBinds;

        /// <summary>Monotonically incremented whenever bindings change (for views that cache formatted labels).</summary>
        internal static int Version => _version;

        /// <summary>The bindings changed (a rebind, a reset, a settings load): the lookups are rebuilt on the next read.</summary>
        internal static void Changed() => _version++;

#if UNITY_EDITOR
        /// <summary>
        /// Tests: forget the run's cached key lookups and capture state, so the next read starts from the test data
        /// folder's bindings rather than a previous test's (or the machine's) rebinds.
        /// </summary>
        internal static void ResetForTest()
        {
            _version = 0; _builtVersion = -1; _builtFor = null; _runBinds = null;
            Array.Clear(Resolved, 0, Resolved.Length);
            Array.Clear(WithheldKeys, 0, WithheldKeys.Length);
            for (int i = 0; i < ModeActions.Length; i++) ModeActions[i] = -1;
            ResetCaptureState();
        }
#endif

        /// <summary>
        /// <c>--bind=id:Key[,id:Key]</c>: this run's rebinds over the saved ones, never saved (the self-check's way to
        /// rebind). Ids are the table's (<see cref="FfxuKeyInfo.Id"/>), keys the Input System's names (F7, K, Minus).
        /// </summary>
        internal static (string Id, Key Key)[] ParseBinds(string? arg)
        {
            var list = new List<(string, Key)>();
            if (string.IsNullOrEmpty(arg)) return list.ToArray();
            foreach (var part in arg!.Split(','))
            {
                int colon = part.IndexOf(':');
                if (colon <= 0) colon = part.IndexOf('=');
                if (colon <= 0) continue;
                string id = part.Substring(0, colon).Trim();
                if (TryParseKey(part.Substring(colon + 1), out Key key)
                    && Array.Exists(Table, t => t.Id == id && t.Rebindable)) list.Add((id, key));
                else Debug.LogWarning($"ffx: --bind: '{part}' is not an FFXU action and key");
            }
            return list.ToArray();
        }

        private static void Build()
        {
            var prefs = UserSettings.Current;
            if (_builtVersion == _version && ReferenceEquals(_builtFor, prefs)) return;
            _builtVersion = _version; _builtFor = prefs;
            _runBinds ??= ParseBinds(GameSettings.Arg("bind"));
            for (int i = 0; i < Table.Length; i++)
            {
                var key = KeyOf(prefs, (FfxuAction)i);
                foreach (var (id, bound) in _runBinds) if (id == Table[i].Id) key = bound;
                Resolved[i] = key;
            }
            Array.Clear(WithheldKeys, 0, WithheldKeys.Length);
            for (int i = 0; i < Table.Length; i++)
                if (Table[i].Withheld && (int)Resolved[i] is int k && k > 0 && k < WithheldKeys.Length) WithheldKeys[k] = true;
            for (int i = 0; i < ModeActions.Length; i++) ModeActions[i] = -1;
            ModeScan(FfxuAction.OwnConfirm, GameInput.ConfirmAction);
            ModeScan(FfxuAction.OwnCancel, GameInput.CancelAction);
            ModeScan(FfxuAction.OwnMenu, GameInput.TriangleAction);
            ModeScan(FfxuAction.CameraLock, 0);
        }
        private static void ModeScan(FfxuAction a, int action)
        {
            if (ScanCode.Of(Resolved[(int)a]) is int scan && (uint)scan < 256) ModeActions[scan] = action;
        }

        /// <summary>The key <paramref name="a"/> has in this run (saved rebinds and <c>--bind=</c>).</summary>
        internal static Key KeyOf(FfxuAction a) { Build(); return Resolved[(int)a]; }
        /// <summary>The scan code of <paramref name="a"/>'s key in this run, or 0.</summary>
        internal static int ScanOf(FfxuAction a) => ScanCode.Of(KeyOf(a)) ?? 0;

        /// <summary>The action's key went down this frame (the player's keyboard).</summary>
        internal static bool Pressed(FfxuAction a) => Pressed(ScreenKeyboard(), a);
        internal static bool Pressed(Keyboard? k, FfxuAction a)
        {
            if (k == null) return false;
            var key = KeyOf(a);
            return key != Key.None && k[key].wasPressedThisFrame;
        }
        /// <summary>The action's key is held.</summary>
        internal static bool Held(FfxuAction a) => Held(ScreenKeyboard(), a);
        internal static bool Held(Keyboard? k, FfxuAction a)
        {
            if (k == null) return false;
            var key = KeyOf(a);
            return key != Key.None && k[key].isPressed;
        }

        /// <summary>The game never gets <paramref name="key"/>: a fixed FFXU key, an always-FFXU action, or a bound Lua mod key.</summary>
        internal static bool Withheld(Key key)
        {
            if (FixedWithheld(key) || ModKeys.IsBound(key)) return true;
            Build();
            int k = (int)key;
            return k > 0 && k < WithheldKeys.Length && WithheldKeys[k];
        }

        /// <summary>In Third and First person: the game action the key with <paramref name="scan"/> sends instead of its
        /// binding (0: nothing, the camera lock), or -1 when it is not one of the own-camera keys.</summary>
        internal static int ModeAction(int scan)
        {
            Build();
            return (uint)scan < 256 ? ModeActions[scan] : -1;
        }

        // ---- capture, text-field focus, and held-key release guard (lane B74) ---------------------------------------

        private const uint NameEntryMask = 0x4000;
        internal const ushort PadLeftStick = 0x40;
        internal const ushort PadRightStick = 0x80;

        private static readonly List<UIDocument> WatchedDocs = new(4);
        private static readonly bool[] BlockedKeys = new bool[512];
        private static int _blockedKeyCount;
        private static ushort _blockedPad;
        private static int _blockedFrame = -1;
        private static bool _wasTextFocused;
        private static bool _assumeFocusCached;
        private static bool _assumeFocus;
        internal static Func<bool>? TextFocusOverrideForTest;
        internal static Func<bool>? BindingOverrideForTest;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCaptureState()
        {
            WatchedDocs.Clear();
            ClearBlocked();
            _wasTextFocused = false;
            _assumeFocusCached = false;
            _assumeFocus = false;
            TextFocusOverrideForTest = null;
            BindingOverrideForTest = null;
            BugReportUpOverrideForTest = null;
        }

        private static bool AssumeFocus()
        {
            if (!_assumeFocusCached) { _assumeFocus = GameSettings.Flag("assume-focus"); _assumeFocusCached = true; }
            return _assumeFocus;
        }

        /// <summary>Registers a UI Toolkit document so <see cref="TextFieldFocused"/> sees any visible text field
        /// focused in it and hidden/off-screen elements are blurred synchronously if UI Toolkit tries to focus them.</summary>
        internal static void WatchTextFocus(UIDocument? doc)
        {
            if (doc == null) return;
            if (!WatchedDocs.Contains(doc)) WatchedDocs.Add(doc);
            if (doc.rootVisualElement is { } root)
            {
                root.UnregisterCallback<FocusInEvent>(OnFocusIn, TrickleDown.TrickleDown);
                root.RegisterCallback<FocusInEvent>(OnFocusIn, TrickleDown.TrickleDown);
                root.UnregisterCallback<FocusEvent>(OnFocus, TrickleDown.TrickleDown);
                root.RegisterCallback<FocusEvent>(OnFocus, TrickleDown.TrickleDown);
            }
        }

        internal static void UnwatchTextFocus(UIDocument? doc)
        {
            if (doc == null) return;
            if (doc.rootVisualElement is { } root)
            {
                root.UnregisterCallback<FocusInEvent>(OnFocusIn, TrickleDown.TrickleDown);
                root.UnregisterCallback<FocusEvent>(OnFocus, TrickleDown.TrickleDown);
            }
            WatchedDocs.Remove(doc);
        }

        private static void OnFocusIn(FocusInEvent e) => RejectHiddenFocus(e);
        private static void OnFocus(FocusEvent e) => RejectHiddenFocus(e);

        internal static bool ShouldRejectFocus(VisualElement? element, bool warming) =>
            !warming && element != null && !IsElementVisibleOnScreen(element);

        private static void RejectHiddenFocus(EventBase e)
        {
            if (e.target is VisualElement ve && ShouldRejectFocus(ve, BugReports.Warming))
            {
                e.StopImmediatePropagation();
                ve.Blur();
            }
        }

        /// <summary>True when <paramref name="focused"/> is an editable UI Toolkit text field or lives inside one.</summary>
        internal static bool IsTextInput(Focusable? focused)
        {
            for (var cur = focused as VisualElement; cur != null; cur = cur.parent)
            {
                if (cur is TextField tf) return !tf.isReadOnly;
                if (cur is IntegerField i) return !i.isReadOnly;
                if (cur is FloatField f) return !f.isReadOnly;
                if (cur.ClassListContains(TextInputBaseField<string>.ussClassName)) return true;
            }
            return false;
        }

        /// <summary>True when <paramref name="element"/> is visible and on screen (not hidden by <c>display: none</c>,
        /// <c>visibility: hidden</c>, zero opacity, off-screen translate, disabled state, or outside the panel bounds).
        /// Pure and zero-allocation; safe to call on elements without a panel in EditMode tests.</summary>
        internal static bool IsElementVisibleOnScreen(VisualElement? element)
        {
            if (element == null) return false;
            var panel = element.panel;
            if (panel != null && (!element.enabledInHierarchy || !element.canGrabFocus)) return false;
            for (var cur = element; cur != null; cur = cur.parent)
            {
                if (!cur.visible) return false;
                var disp = cur.style.display;
                if (disp.keyword == StyleKeyword.Undefined)
                {
                    if (disp.value == DisplayStyle.None) return false;
                }
                else if (panel != null && cur.resolvedStyle.display == DisplayStyle.None)
                {
                    return false;
                }

                var vis = cur.style.visibility;
                if (vis.keyword == StyleKeyword.Undefined)
                {
                    if (vis.value == Visibility.Hidden) return false;
                }
                else if (panel != null && cur.resolvedStyle.visibility == Visibility.Hidden)
                {
                    return false;
                }

                var op = cur.style.opacity;
                if (op.keyword == StyleKeyword.Undefined)
                {
                    if (op.value <= 0f) return false;
                }
                else if (panel != null && cur.resolvedStyle.opacity <= 0f)
                {
                    return false;
                }

                // a ScrollView scrolls by translating its content: a long list scrolled far down is still on screen
                if (cur.ClassListContains(ScrollView.contentUssClassName)) continue;
                var tr = cur.style.translate;
                if (tr.keyword == StyleKeyword.Undefined)
                {
                    var v = tr.value;
                    if ((v.x.unit == LengthUnit.Pixel && Mathf.Abs(v.x.value) >= 10000f)
                        || (v.y.unit == LengthUnit.Pixel && Mathf.Abs(v.y.value) >= 10000f))
                        return false;
                }
                else if (panel != null)
                {
                    var rv = cur.resolvedStyle.translate;
                    if (Mathf.Abs(rv.x) >= 10000f || Mathf.Abs(rv.y) >= 10000f)
                        return false;
                }
            }
            return true;
        }

        /// <summary>True when <paramref name="focused"/> is an editable text input that is actually visible on screen.</summary>
        internal static bool IsVisibleTextInput(Focusable? focused) =>
            focused is VisualElement ve && IsTextInput(focused) && IsElementVisibleOnScreen(ve);

        /// <summary>
        /// Enables or disables keyboard focus on a UI Toolkit text input (the outer field, its <c>unity-text-input</c>
        /// container, and its inner <see cref="TextElement"/>), blurring focus if it currently sits inside the field
        /// when disabling. Ensures hidden pre-built fields can never grab or hold focus.
        /// </summary>
        internal static void SetInputFocusable(VisualElement? field, bool focusable)
        {
            if (field == null) return;
            if (!focusable)
            {
                var focused = field.panel?.focusController?.focusedElement as VisualElement;
                if (focused != null && (focused == field || field.Contains(focused))) focused.Blur();
            }
            field.focusable = focusable;
            if (field.Q(className: TextInputBaseField<string>.inputUssClassName) is { } inner)
            {
                inner.focusable = focusable;
                if (inner.Q<TextElement>() is { } textEl) textEl.focusable = focusable;
            }
        }

        /// <summary>
        /// Lane B290: a text field that takes the keys only when asked. It starts unfocusable, so UI Toolkit's own
        /// navigation can never move into it while it is merely shown (the Mods page's filter box, live 2026-12-14; the
        /// bug report's hidden field, B135). A click on it focuses it; when the focus leaves the field and its parts,
        /// it is unfocusable again. The owner asks for the keys with <see cref="FocusField"/> (for example on Tab).
        /// While it has the focus, UI Toolkit's own navigation events and Tab key-downs stop at the field (as
        /// CharacterRenameView and GameStoppedView do for navigation): the owner's keys already act, and the Tab that
        /// asked for the keys otherwise reaches the now-focused field, which moves the focus straight out again (live,
        /// focused window, 2026-12-14).
        /// </summary>
        internal static void FocusOnDemand(VisualElement? field)
        {
            if (field == null) return;
            SetInputFocusable(field, false);
            field.RegisterCallback<PointerDownEvent>(_ => FocusField(field), TrickleDown.TrickleDown);
            field.RegisterCallback<NavigationMoveEvent>(StopNavigation, TrickleDown.TrickleDown);
            field.RegisterCallback<NavigationSubmitEvent>(StopNavigation, TrickleDown.TrickleDown);
            field.RegisterCallback<NavigationCancelEvent>(StopNavigation, TrickleDown.TrickleDown);
            // a text field's own Tab handling moves the focus on: Tab belongs to the owner (it asked for the keys)
            field.RegisterCallback<KeyDownEvent>(StopTab, TrickleDown.TrickleDown);
            field.RegisterCallback<FocusOutEvent>(e =>
            {
                // the focus moving between the field and its own text input is not leaving it
                if (e.relatedTarget is VisualElement next && (next == field || field.Contains(next))) return;
                SetInputFocusable(field, false);
            });
        }

        /// <summary>A navigation event at a <see cref="FocusOnDemand"/> field goes no further and moves no focus.</summary>
        internal static void StopNavigation(EventBase e)
        {
            e.StopPropagation();
            (e.target as VisualElement)?.focusController?.IgnoreEvent(e);
        }

        /// <summary>A Tab key-down at a <see cref="FocusOnDemand"/> field is not typed and moves no focus.</summary>
        internal static void StopTab(KeyDownEvent e)
        {
            if (e.keyCode != KeyCode.Tab && e.character != '\t') return;
            e.StopImmediatePropagation();
            (e.target as VisualElement)?.focusController?.IgnoreEvent(e);
        }

        /// <summary>Hands <paramref name="field"/> (set up by <see cref="FocusOnDemand"/>) the keys.</summary>
        internal static void FocusField(VisualElement? field)
        {
            if (field == null) return;
            SetInputFocusable(field, true);
            field.Focus();
        }

        /// <summary>
        /// Disables UI Toolkit focus on <paramref name="root"/> and every descendant in its visual hierarchy
        /// (including internal <see cref="ScrollView"/> scroller sliders and <see cref="Slider"/> draggers),
        /// so arrow-key navigation never moves focus into off-screen or non-focusable UI controls.
        /// </summary>
        internal static void DisableFocusRecursive(VisualElement? root)
        {
            if (root == null) return;
            root.focusable = false;
            // A ListView hands its focus to its scroll view's content (delegatesFocus). Leave that content focusable:
            // with it off, Focus() on the list lands nowhere and Enter or the pad's South no longer chooses a row (the
            // save screens' list). The list's own focusable stays the owner's switch; its scrollers are still turned off.
            if (root is BaseVerticalCollectionView && root.Q<ScrollView>() is { } listScroll)
            {
                listScroll.focusable = false;
                DisableFocusRecursive(listScroll.verticalScroller);
                DisableFocusRecursive(listScroll.horizontalScroller);
                return;
            }
            int count = root.hierarchy.childCount;
            for (int i = 0; i < count; i++)
                DisableFocusRecursive(root.hierarchy[i]);
        }

        /// <summary>
        /// Blurs any element in a watched UI document that still holds keyboard focus while hidden or off screen
        /// (skipping during the bug-report box's two-frame boot warm-up). Allocation 0.
        /// </summary>
        internal static void BlurHiddenFocus()
        {
            if (BugReports.Warming) return;
            for (int i = WatchedDocs.Count - 1; i >= 0; i--)
            {
                var doc = WatchedDocs[i];
                if (doc == null) { WatchedDocs.RemoveAt(i); continue; }
                if (!doc.isActiveAndEnabled) continue;
                var focused = doc.rootVisualElement?.panel?.focusController?.focusedElement;
                if (focused is VisualElement ve && !IsElementVisibleOnScreen(ve))
                    ve.Blur();
            }
        }

        /// <summary>True while any watched UI Toolkit panel has keyboard focus on a visible, editable text field. Allocation 0.</summary>
        /// <remarks>A mod's question counts as one (API 66): its keys are its own, whatever else reads them.</remarks>
        internal static bool TextFieldFocused() => ModKeys.QuestionHasKeys || TextFieldHasKeys();

        /// <summary>The same without a mod's question: for the question's own keys, and for the bug report's, which opens over it.</summary>
        internal static bool TextFieldHasKeys()
        {
            if (TextFocusOverrideForTest != null) return TextFocusOverrideForTest();
            if (ModKeys.Typing) return true; // lane B597: a mod window's field, and the frame it let go in
            for (int i = WatchedDocs.Count - 1; i >= 0; i--)
            {
                var doc = WatchedDocs[i];
                if (doc == null) { WatchedDocs.RemoveAt(i); continue; }
                if (!doc.isActiveAndEnabled) continue;
                var focused = doc.rootVisualElement?.panel?.focusController?.focusedElement;
                if (focused != null && IsVisibleTextInput(focused)) return true;
            }
            return false;
        }

        // ---- the screen key gate (lane B572) ------------------------------------------------------------------------
        // An FFXU screen that reads the keyboard itself (its list keys, Confirm/Back, letter shortcuts) reads it through
        // here, so a key typed into a text field (the bug report's box, a mod window's field) never also steps a list or
        // picks a destination under it. The text field's owner (name entry, the save rename, the bug report, the editors)
        // reads its own keys as before.

        /// <summary>Test seam: stands in for "the bug report box is up" (null: <see cref="BugReports.Active"/>).</summary>
        internal static Func<bool>? BugReportUpOverrideForTest;

        /// <summary>The one rule for whether a screen may read its own keys this frame. Pure, for EditMode tests.</summary>
        internal static bool ScreenInputFree(bool textFocused, bool bugReportUp) => !textFocused && !bugReportUp;

        /// <summary>True while no visible text field has the keys and the bug report box is not up. Allocation 0.</summary>
        internal static bool ScreenInputFree() =>
            ScreenInputFree(TextFieldFocused() || ModKeys.ControlHasKeys, BugReportUp);

        /// <summary>The same for a mod's ask to type: the press on a control that made it is no reason to refuse it.</summary>
        internal static bool TypingFree() => ScreenInputFree(TextFieldFocused(), BugReportUp);
        /// <summary>The pad for the mod windows' own scrolling: a control that took the d-pad has not taken the right stick.</summary>
        internal static Gamepad? WindowPad() => TypingFree() ? Gamepad.current : null;

        private static bool BugReportUp => BugReportUpOverrideForTest != null ? BugReportUpOverrideForTest() : BugReports.Active;

        /// <summary>The keyboard and the pad for a mod's question alone, which every other screen's gate is closed for. False
        /// while the bug report's box or a text field has them, or another program.</summary>
        internal static bool QuestionInput(GameHost? host, out Keyboard? keyboard, out Gamepad? pad)
        {
            bool free = WindowFocused(host) && ScreenInputFree(TextFieldHasKeys(), BugReportUp);
            keyboard = free ? Keyboard.current : null;
            pad = free ? Gamepad.current : null;
            return free;
        }

        /// <summary>The keyboard for a screen's own key reads: null while <see cref="ScreenInputFree()"/> is false, so a
        /// screen that tests <c>kb != null</c> takes no key typed into a text field.</summary>
        internal static Keyboard? ScreenKeyboard() => ScreenInputFree() ? Keyboard.current : null;

        /// <summary>The pad for a screen's own reads, null while the bug report box or a text field has the input.</summary>
        internal static Gamepad? ScreenPad() => ScreenInputFree() ? Gamepad.current : null;

        /// <summary>Lane B597: an Enter key is down now, whoever has the keys (a text field tells its first press from the
        /// keyboard's repeats).</summary>
        internal static bool EnterHeld() =>
            Keyboard.current is { } k && (k.enterKey.isPressed || k.numpadEnterKey.isPressed);

        /// <summary>The one rule for whether non-capturing FFXU hotkeys may fire. Pure, for EditMode tests.</summary>
        internal static bool HotkeysFree(bool focused, bool captured, bool textFocused) =>
            focused && !captured && !textFocused;

        /// <summary>True while Settings › Controls is waiting for a key bind.</summary>
        internal static bool BindingKey() =>
            BindingOverrideForTest != null ? BindingOverrideForTest() : UI.Ui.Instance?.Pause?.Options?.Editing == true;

        /// <summary>True when the player window is focused (or <c>--assume-focus</c> is active).</summary>
        internal static bool WindowFocused(GameHost? host) =>
            host != null ? host.Focused : (Application.isFocused || AssumeFocus());

        /// <summary>Pure gate for the F11 fullscreen key: fires whenever focused and not capturing a Controls binding.</summary>
        internal static bool FullscreenKeyAllowed(bool focused, bool bindingKey) =>
            focused && !bindingKey;

        /// <summary>Whether F11 may act now: <see cref="FullscreenKeyAllowed"/>, and no mod window's text field has the
        /// keys (lane B597).</summary>
        internal static bool FullscreenKeyFree(GameHost? host) =>
            FullscreenKeyAllowed(WindowFocused(host), BindingKey()) && !ModKeys.TextInputFocused;

        /// <summary>F11 pressed while the window is focused and Settings › Controls is not waiting for a key bind.</summary>
        internal static bool FullscreenKeyReady(GameHost? host, Keyboard? k)
        {
            if (k == null || !FullscreenKeyFree(host)) return false;
            var key = KeyOf(FfxuAction.Fullscreen);
            return key != Key.None && k[key].wasPressedThisFrame && !IsKeyBlocked(k, key);
        }

        /// <summary>
        /// Lane B183: pure gate for the bug report key (Insert). Fires over any open overlay (enlarged room map,
        /// room graph, menus, developer panels) as long as the window is focused, Settings › Controls is not
        /// capturing a key bind, and no visible text field has keyboard focus.
        /// </summary>
        internal static bool BugReportKeyAllowed(bool focused, bool bindingKey, bool textFocused) =>
            focused && !bindingKey && !textFocused;

        /// <summary>Bug report key pressed while focused, not binding a key, and not typing in a visible text field.</summary>
        internal static bool BugReportKeyReady(GameHost? host, Keyboard? k)
        {
            if (k == null || !BugReportKeyAllowed(WindowFocused(host), BindingKey(), TextFieldHasKeys())) return false;
            var key = KeyOf(FfxuAction.BugReport);
            return key != Key.None && k[key].wasPressedThisFrame && !IsKeyBlocked(k, key);
        }

        /// <summary>True while the window is focused, no view captures input (including the PC menu unless
        /// <paramref name="allowPcMenu"/> is true and Settings › Controls is not waiting for a key bind, plus game
        /// name entry), and no UI Toolkit text field has keyboard focus.</summary>
        internal static bool HotkeysFree(GameHost? host, bool allowPcMenu = false)
        {
            bool focused = WindowFocused(host);
            bool pcBlocked = host != null && host.PcCaptured && (!allowPcMenu || BindingKey());
            bool captured = host != null && (host.Captured || pcBlocked
                || (host.View.Current is { } s && (s.Menus.MainMask & NameEntryMask) != 0));
            return HotkeysFree(focused, captured, TextFieldFocused() || ModKeys.ControlHasKeys);
        }

        internal static void ClearBlocked()
        {
            Array.Clear(BlockedKeys, 0, BlockedKeys.Length);
            _blockedKeyCount = 0;
            _blockedPad = 0;
            _blockedFrame = -1;
        }

        /// <summary>Withholds every currently pressed key and pad button from <see cref="PressedFree"/>,
        /// <see cref="HeldFree"/>, <see cref="PadPressedFree"/> and <see cref="PadHeldFree"/> until released
        /// (called when a capturing view lets go or a text field blurs).</summary>
        internal static void BlockHeld() => BlockHeld(Keyboard.current, Gamepad.current);

        internal static void BlockKey(Key key, int frame)
        {
            _blockedFrame = frame;
            int code = (int)key;
            if ((uint)code < (uint)BlockedKeys.Length && !BlockedKeys[code])
            {
                BlockedKeys[code] = true;
                _blockedKeyCount++;
            }
        }

        internal static void BlockPad(ushort bits, int frame)
        {
            _blockedFrame = frame;
            _blockedPad |= bits;
        }

        internal static void BlockHeld(Keyboard? k, Gamepad? p)
        {
            int frame = Time.frameCount;
            _blockedFrame = frame;
            if (k != null)
            {
                var all = k.allKeys;
                for (int i = 0; i < all.Count; i++)
                {
                    var key = all[i];
                    if (key.isPressed || key.wasPressedThisFrame) BlockKey(key.keyCode, frame);
                }
            }
            if (p != null) _blockedPad |= ReadPadButtons(p, includePressedThisFrame: true);
        }

        /// <summary>Clears any blocked key or pad button once released; also blocks held controls when a text field blurs.
        /// Called once per frame at the top of <see cref="GameHost.Update"/>.</summary>
        internal static void TickBlocked() => TickBlocked(Keyboard.current, Gamepad.current);

        internal static void TickBlocked(Keyboard? k, Gamepad? p)
        {
            BlurHiddenFocus();
            bool textFocused = TextFieldFocused();
            if (_wasTextFocused && !textFocused) BlockHeld(k, p);
            _wasTextFocused = textFocused;

            int frame = Time.frameCount;
            if (_blockedKeyCount > 0)
            {
                if (k == null)
                {
                    Array.Clear(BlockedKeys, 0, BlockedKeys.Length);
                    _blockedKeyCount = 0;
                }
                else
                {
                    for (int i = 1; i < BlockedKeys.Length && _blockedKeyCount > 0; i++)
                    {
                        if (!BlockedKeys[i]) continue;
                        var ctrl = k[(Key)i];
                        IsKeyBlocked((Key)i, ctrl.isPressed, ctrl.wasPressedThisFrame, frame);
                    }
                }
            }
            if (_blockedPad != 0)
            {
                if (p == null) _blockedPad = 0;
                else
                {
                    bool sameFrame = frame == _blockedFrame;
                    ushort held = ReadPadButtons(p, includePressedThisFrame: false);
                    ushort fresh = sameFrame ? (ushort)0 : ReadPadButtons(p, includePressedThisFrame: true, onlyPressedThisFrame: true);
                    _blockedPad = (ushort)(_blockedPad & held & ~fresh);
                }
            }
        }

        /// <summary>True while <paramref name="key"/> is still withheld after a capture release or text-field blur.</summary>
        internal static bool IsKeyBlocked(Keyboard? k, Key key)
        {
            int code = (int)key;
            if ((uint)code >= (uint)BlockedKeys.Length || !BlockedKeys[code] || k == null) return false;
            var ctrl = k[key];
            return IsKeyBlocked(key, ctrl.isPressed, ctrl.wasPressedThisFrame, Time.frameCount);
        }

        internal static bool IsKeyBlocked(Key key, bool isPressed, bool wasPressedThisFrame, int frame)
        {
            int code = (int)key;
            if ((uint)code >= (uint)BlockedKeys.Length || !BlockedKeys[code]) return false;
            if (!isPressed || (frame != _blockedFrame && wasPressedThisFrame))
            {
                BlockedKeys[code] = false;
                if (_blockedKeyCount > 0) _blockedKeyCount--;
                return false;
            }
            return true;
        }

        /// <summary>The action's key went down this frame while hotkeys are free and not withheld from a release.</summary>
        internal static bool PressedFree(GameHost? host, FfxuAction a, bool allowPcMenu = false) =>
            PressedFree(host, Keyboard.current, a, allowPcMenu);
        internal static bool PressedFree(GameHost? host, Keyboard? k, FfxuAction a, bool allowPcMenu = false)
        {
            if (k == null || !HotkeysFree(host, allowPcMenu)) return false;
            var key = KeyOf(a);
            return key != Key.None && k[key].wasPressedThisFrame && !IsKeyBlocked(k, key);
        }

        /// <summary>The action's key is held while hotkeys are free and not withheld from a release.</summary>
        internal static bool HeldFree(GameHost? host, FfxuAction a) => HeldFree(host, Keyboard.current, a);
        internal static bool HeldFree(GameHost? host, Keyboard? k, FfxuAction a)
        {
            if (k == null || !HotkeysFree(host)) return false;
            var key = KeyOf(a);
            return key != Key.None && k[key].isPressed && !IsKeyBlocked(k, key);
        }

        /// <summary>A pad hotkey button (e.g. <see cref="PadRightStick"/>, <see cref="PadLeftStick"/>) went down this
        /// frame while hotkeys are free and not withheld from a release.</summary>
        internal static bool PadPressedFree(GameHost? host, Gamepad? pad, ushort buttonBit)
        {
            if (pad == null || !HotkeysFree(host)) return false;
            var ctrl = PadControl(pad, buttonBit);
            return ctrl != null && ctrl.wasPressedThisFrame && !IsPadBlocked(buttonBit, ctrl.isPressed, ctrl.wasPressedThisFrame, Time.frameCount);
        }

        /// <summary>A pad hotkey button is held while hotkeys are free and not withheld from a release.</summary>
        internal static bool PadHeldFree(GameHost? host, Gamepad? pad, ushort buttonBit)
        {
            if (pad == null || !HotkeysFree(host)) return false;
            var ctrl = PadControl(pad, buttonBit);
            return ctrl != null && ctrl.isPressed && !IsPadBlocked(buttonBit, ctrl.isPressed, ctrl.wasPressedThisFrame, Time.frameCount);
        }

        internal static bool IsPadBlocked(ushort bit, bool isPressed, bool wasPressedThisFrame, int frame)
        {
            if ((_blockedPad & bit) == 0) return false;
            if (!isPressed || (frame != _blockedFrame && wasPressedThisFrame))
            {
                _blockedPad &= (ushort)~bit;
                return false;
            }
            return true;
        }

        private static ButtonControl? PadControl(Gamepad p, ushort bit) => bit switch
        {
            PadLeftStick => p.leftStickButton,
            PadRightStick => p.rightStickButton,
            _ => null,
        };

        private static ushort ReadPadButtons(Gamepad p, bool includePressedThisFrame, bool onlyPressedThisFrame = false)
        {
            ushort mask = 0;
            if (PadActive(p.leftStickButton, includePressedThisFrame, onlyPressedThisFrame)) mask |= PadLeftStick;
            if (PadActive(p.rightStickButton, includePressedThisFrame, onlyPressedThisFrame)) mask |= PadRightStick;
            return mask;
        }

        private static bool PadActive(ButtonControl b, bool includePressedThisFrame, bool onlyPressedThisFrame) =>
            onlyPressedThisFrame ? b.wasPressedThisFrame : (b.isPressed || (includePressedThisFrame && b.wasPressedThisFrame));
    }
}
