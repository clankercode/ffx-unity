// FFXU (lane B444, sphere-playback-control): a scene the game plays through a hidden walker is a cutscene.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Whether the game holds the scene while its control flag says the player has it. A recorded sphere's playback
    /// (Yuna's sphere at the Mi'ihen agency, <c>is/isho0000</c>) runs its rail camera off an invisible walker: the
    /// script makes the party leader the player, lifts it 50 units (<c>ChrSetOffset</c>), turns the menu off
    /// (<c>CtrlSetByte1Bit4(0)</c>, the bit <c>AtelGetHyoukaMenuEnable</c> reads), hides the minimap and gives control
    /// (<c>ControlEnable</c>). The game's control flag is then on for the whole scene, so FFXU took it for the field: the
    /// player steered the walker (and with it the camera), click-to-move and the minimap came on, and a bug report
    /// called it the field.
    ///
    /// The rule: the control flag is on, outside battles and room changes, no game menu is open (a menu's own
    /// directions are never taken), the game refuses its menu (save availability 2, the game's own
    /// <c>TOMenuTryOpen</c> test) and no player character has been drawn in the room for
    /// <see cref="SettleUpdates"/> updates. In a real field scene the leader is drawn within a few updates of the room's
    /// first frame (147 of 148 owner snapshots with control in the field; the one other is this scene), and once it has
    /// been drawn for <see cref="SeenUpdates"/> updates in a row the room can't become held again, so a leader culled by
    /// FFXU's own cameras or a menu briefly refused never takes the player's control away. A shorter draw (the walker on
    /// the room's first update, before the script hides it) doesn't count; a leader drawn now always ends a hold.
    /// Lane mp-scene-actors: one who is not drawn only because a mod hides him counts as drawn (<see cref="LeaderVeil"/>).
    /// </summary>
    internal static class SceneHold
    {
        /// <summary>The save availability that says the game refuses its menu and saves here (<c>ffxu_save_availability</c>).
        /// Lane B546 review: a cutscene now answers 7, which carries the same refusal (no free control, the menu still
        /// enabled); a hidden walker with control on answers 2, as before.</summary>
        internal const int SaveBlocked = 2;

        /// <summary>Lane B546: the save availability of a cutscene in a playable room (<c>ffxu_save_availability</c> 7):
        /// the player has no control and the menu is enabled, so a held scene here is never the field.</summary>
        internal const int SaveScene = 7;

        /// <summary>
        /// Updates the rule must hold before the scene counts as held (1 s at 30 updates a second): a room's first
        /// frames, before its leader is drawn, never take the player's keys away mid-walk.
        /// </summary>
        internal const uint SettleUpdates = 30;

        /// <summary>
        /// Updates in a row the leader must be drawn before the room counts as a field. The game draws a recorded
        /// sphere's walker on the room's first update, before its script hides and lifts it (live, map 381); a field's
        /// leader stays drawn.
        /// </summary>
        internal const uint SeenUpdates = 10;

        /// <summary>The game holds the scene now: no player control from FFXU, the game's camera.</summary>
        internal static bool Holds { get; private set; }

        private static ushort _map = ushort.MaxValue;
        private static string _level = "";
        private static bool _leaderSeen, _counting, _told;
        private static uint _since, _roomFirst, _drawnRun, _drawnLast;

        /// <summary>The rule on one update's facts (see the class).</summary>
        internal static bool Rule(bool playerControl, bool battle, bool mapChange, bool gameMenu, int saveAvailability,
            bool leaderSeen) =>
            playerControl && !battle && !mapChange && !gameMenu
            && (saveAvailability == SaveBlocked || saveAvailability == SaveScene) && !leaderSeen;

        /// <summary>A game menu is open (the main menu, a save screen, the sphere grid): its cursor reads the directions.</summary>
        internal static bool GameMenu(Snapshot s) =>
            s.Menus.MainMask != 0 || UI.SaveLoadView.MachineShowsScreen(s.Menus.SaveState) || s.SphereGrid.Open;

        /// <summary>Whether a player character is drawn (the game draws it: <see cref="GameStateView.Drawn"/>).</summary>
        internal static bool LeaderDrawn(List<Actor> actors)
        {
            for (int i = 0; i < actors.Count; i++)
                if (actors[i].Player && GameStateView.Drawn(actors[i])) return true;
            return false;
        }

        /// <summary>The player has control as FFXU takes it: the game's flag, unless the game holds the scene.</summary>
        internal static bool PlayerControl(World w) => w.PlayerControl && !Holds;

        /// <summary>The main-menu bit of the game's battle results screen (<c>g_TkMenuMainActiveMask</c> 0x20000),
        /// the same bit <c>BattleEndView</c> reads to know the results are the game's own and open.</summary>
        internal const uint BattleResultsMask = 0x20000;

        /// <summary>The game's battle results screen is up (<c>TkBtlEndCtrl</c> runs: its menu bit is in the main
        /// mask), whatever it carries: a battle's results, a battle's empty results (most flees), the equipment
        /// exchange (a battle's spoils that do not fit, or a chest's gear). The field loop's driver stands still
        /// for all of it.</summary>
        internal static bool ResultsScreenOpen(Snapshot s) =>
            s.Menus.BattleEnd.Open && (s.Menus.MainMask & BattleResultsMask) != 0;

        /// <summary>
        /// The battle results screen is up and a battle is behind it: the one rule every reader shares (the host's
        /// <c>ModState.Results</c>, the field loop's host, its driver and its self-test). The snapshot alone tells a
        /// battle's results from a chest's gear exchange only by what they carry (<c>BattleEndView.IsBattleResults</c>:
        /// party rows, gil won, spoils), and a battle no party member took a turn in, or one that gives nothing at
        /// all, carries none of the three (lane B461: the game's own word for a chest is not in the snapshot). So the
        /// rule also remembers the battle: <see cref="Tick"/> saw the battle flag, or this screen, within
        /// <see cref="BattleTailUpdates"/>. A screen like that is a battle's tail whatever it carries.
        ///
        /// A battle's tail, the equipment exchange a battle's spoils open included, pauses the auto-run (like the
        /// battle) instead of ending it, whatever the results-skip setting (skipped results still pass through the
        /// page; unskipped results wait for the player's Confirm). Its pages are message windows, so they also set
        /// "messages up". A chest's exchange has no battle behind it and carries nothing: it is no battle's tail,
        /// and the screen's menu bit makes it a menu (lane B553 review: the lane's rule read a page that carries
        /// nothing as one, and a won battle ended the run as "cutscene").
        /// </summary>
        internal static bool BattleResultsOpen(Snapshot s) =>
            ResultsScreenOpen(s) && (BattleTail(s.Update) || UI.BattleEndView.IsBattleResults(s.Menus.BattleEnd));

        /// <summary>
        /// How long after the battle flag, or the results screen, was last seen a results screen still counts as that
        /// battle's tail, in game updates (~30 s at 30 a second): the return to the field after an escape takes
        /// seconds, and no battle shows results later than that. Past it a screen is judged by what it carries alone.
        /// </summary>
        internal const uint BattleTailUpdates = 900;
        private const uint Never = uint.MaxValue;

        /// <summary>The update <see cref="Tick"/> last saw the battle flag or the results screen on (<see cref="Never"/>
        /// before any, and after <see cref="Clear"/>).</summary>
        private static uint _tailLast = Never;

        /// <summary>Whether the results screen of this update is a battle's tail by the battle remembered (see
        /// <see cref="BattleResultsOpen"/>).</summary>
        private static bool BattleTail(uint update) => _tailLast != Never && update - _tailLast <= BattleTailUpdates;

        /// <summary>A field room's level ("/map/..."): the only levels the field loop's room tracking, walk meshes
        /// and steering are for (a battle map is not one).</summary>
        internal static bool FieldRoom(string level) => level.StartsWith("/map/", StringComparison.Ordinal);

        /// <summary>
        /// Lane B553 review: whether the field loop driver may steer this frame (FieldLoopDriver.LateUpdate). The
        /// player has the control (the game's flag, outside a scene hold), the level is a field room, nothing is in
        /// flight (a battle, the battle results screen in any of its forms (<see cref="ResultsScreenOpen"/>), a
        /// pause, a map change, a scene load) and no message window is up. The results page is a battle's tail, so
        /// the driver stands still through it as through the battle: with results-skip off the player presses
        /// Confirm there, and a driver that steered read that press as "player took over" and ended the run (its
        /// stick would also have reached a gear exchange's list). The battle map of a battle's tail (the flag is
        /// off, the field is not back yet) is not a field room.
        /// </summary>
        internal static bool LoopMaySteer(bool playerControl, bool battle, bool results, bool paused, bool mapChange,
            bool sceneLoading, int messages, bool fieldRoom) =>
            playerControl && fieldRoom && !battle && !results && !paused && !mapChange && !sceneLoading && messages == 0;

        /// <summary>
        /// Whether a menu is open for mods (<c>ModState.Menu</c>; ModRuntime's Tick and Read both call it). The PC
        /// menu and the Esc menu always count, over a battle's results page too. A menu screen of the game's own
        /// counts unless it is only that page: the page is a battle's tail (lane B553). Lane B553 review: the lane
        /// had the rule in two forms, and the on-demand read dropped the two menus over the page.
        /// </summary>
        internal static bool ModMenu(bool pcMenu, bool escMenu, bool mainScreen, bool results) =>
            pcMenu || escMenu || (mainScreen && !results);

        /// <summary>Lane B553: advances the tracked field room one frame; true only on a real field-room
        /// change. Tracking freezes while a battle, a map change or a scene load is in flight AND while
        /// the level is not a field room at all ("/map/..." only counts): the battle flag falls a beat
        /// BEFORE the field reloads after a won battle, while the level is still the battle map
        /// ("/btlmap/...") — frozen too, or the battle's tail reads as a room change and ends a run
        /// the field return should resume. The returned-to field room compares against the pre-battle
        /// room (same room: no change); a genuinely different field room still reports a change.</summary>
        internal static bool RoomAdvance(string level, int map, ref string lastLevel, ref int lastMap,
            bool battle, bool mapChange, bool mapLoading)
        {
            bool frozen = battle || mapChange || mapLoading || !FieldRoom(level);
            if (frozen) return false;
            bool changed = level != lastLevel || map != lastMap;
            lastLevel = level;
            lastMap = map;
            return changed;
        }

        /// <summary>Takes this frame's snapshot, the game's save availability and whether a mod hides the leader
        /// (<see cref="LeaderVeil.Tick"/>), once a frame, before input is read.</summary>
        internal static void Tick(Snapshot? s, int saveAvailability, bool leaderHiddenByMod = false)
        {
            if (s == null) { Clear(); return; }
            var w = s.World;
            // Lane B553 review: the battle behind the results screen (BattleResultsOpen). The flag says so while it
            // is on, and so does the screen while it is up (a page waited for stays that battle's tail).
            if (w.Battle || ResultsScreenOpen(s)) _tailLast = s.Update;
            if (w.Map != _map || !string.Equals(w.Level, _level, StringComparison.Ordinal))
            {
                _map = w.Map;
                _level = w.Level;
                _leaderSeen = false;
                _counting = false;
                _told = false;
                _drawnRun = 0;
                _roomFirst = s.Update;
            }
            bool drawn = !w.MapChange && (LeaderDrawn(s.Actors) || leaderHiddenByMod && LeaderVeil.LeaderStands(s.Actors));
            // updates in a row, not frames: many frames show one update (a fast display, a held or paused game)
            if (!drawn) _drawnRun = 0;
            else if (_drawnRun == 0 || s.Update != _drawnLast) _drawnRun++;
            _drawnLast = s.Update;
            if (!_leaderSeen && _drawnRun >= SeenUpdates)
            {
                _leaderSeen = true;
                if (!_told) { _told = true; Debug.Log($"ffx scene hold: map {w.Map} ({w.Event}): the leader drawn from update {s.Update + 1 - SeenUpdates} ({s.Update + 1 - SeenUpdates - _roomFirst} into the room, control {w.PlayerControl}): never held here"); }
            }
            // once a room: why a room with control and no leader drawn is not held (the facts the rule reads)
            if (!_told && !_leaderSeen && w.PlayerControl && !w.Battle && !w.MapChange && s.Update - _roomFirst >= SettleUpdates
                && ((saveAvailability != SaveBlocked && saveAvailability != SaveScene) || GameMenu(s)))
            {
                _told = true;
                Debug.Log($"ffx scene hold: map {w.Map} ({w.Event}): control with no leader drawn, not held: save availability {saveAvailability}, game menu {GameMenu(s)}");
            }
            bool was = Holds;
            if (!Rule(w.PlayerControl, w.Battle, w.MapChange, GameMenu(s), saveAvailability, _leaderSeen || drawn))
            {
                _counting = false;
                Holds = false;
            }
            else
            {
                if (!_counting) { _counting = true; _since = s.Update; }
                Holds = s.Update - _since >= SettleUpdates;
            }
            if (Holds != was)
                Debug.Log(Holds
                    ? $"ffx scene hold: on at map {w.Map} ({w.Event}): the game gives control to a hidden walker with its menu off; FFXU keeps the player's directions and the game's camera"
                    : $"ffx scene hold: off at map {w.Map} ({w.Event})");
        }

        /// <summary>Forgets the room (no game, or the tests).</summary>
        internal static void Clear()
        {
            _map = ushort.MaxValue;
            _level = "";
            _leaderSeen = false;
            _counting = false;
            _told = false;
            _drawnRun = 0;
            Holds = false;
            _tailLast = Never;
        }
    }
}
