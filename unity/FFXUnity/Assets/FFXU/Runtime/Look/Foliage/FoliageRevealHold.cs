// FFXU (lane B141, foliage-distance): the room's first visible picture has its foliage, and the plants fade far away.
#nullable enable
using System;
using System.Globalization;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>
    /// The foliage and flora layers' fade distances (world units from the camera; each layer shrinks to nothing over
    /// the last 25-30% of its distance in its shader). Lane B141 doubled every layer at the owner's request (2026-12-08:
    /// "they should stay visible further away, maybe 2x the distance"); <see cref="Scale"/> is that factor, so a
    /// future change is one number. Low keeps its shorter distances, also doubled.
    /// </summary>
    public static class FoliageDistances
    {
        /// <summary>Lane B141: every layer's distance times this (the pre-B141 distances were the 1x values below).</summary>
        public const float Scale = 2f;
        public const float MinScale = 0.25f;
        public const float MaxScale = 8f;

        /// <summary>Clamps a live distance scale to [<see cref="MinScale"/>, <see cref="MaxScale"/>], falling back to <see cref="Scale"/> for NaN/Infinity.</summary>
        public static float ClampScale(float scale) =>
            float.IsFinite(scale) ? Math.Clamp(scale, MinScale, MaxScale) : Scale;

        /// <summary>Parses <c>--foliage-distance-scale=F</c>; missing, non-positive or non-finite values fall back to <see cref="Scale"/>.</summary>
        public static float ParseScale(string? arg) =>
            float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f) && f > 0f
                ? ClampScale(f) : Scale;

        /// <summary>Generated grass (<see cref="FoliageGrass"/>).</summary>
        public static float Grass(bool high, float scale = Scale) => (high ? 400f : 220f) * scale;
        /// <summary>Ferns and clovers (<c>FloraGroundCover</c>).</summary>
        public static float GroundCover(bool high, float scale = Scale) => (high ? 300f : 180f) * scale;
        /// <summary>Bushes and bush ferns (<c>FloraBushes</c>).</summary>
        public static float Bushes(bool high, float scale = Scale) => (high ? 420f : 240f) * scale;
        /// <summary>Sea grass, kelp and coral (<c>FloraUnderwater</c>); motes keep their own short reach in the shader.</summary>
        public static float Underwater(bool high, float scale = Scale) => (high ? 460f : 280f) * scale;
        /// <summary>Flowers, seed heads and fallen leaves (<c>FloraDetail</c>, High only).</summary>
        public static float Detail(float scale = Scale) => 175f * scale;
        /// <summary>Vines (<c>FloraVines</c>): the full distance whenever the foliage look itself is off or on High.</summary>
        public static float Vines(bool fullDetail, float scale = Scale) => (fullDetail ? 380f : 240f) * scale;
        /// <summary>Path-joint tufts, moss and ferns (<c>FloraJointPlants</c>).</summary>
        public static float JointPlants(bool fullDetail, float scale = Scale) => (fullDetail ? 240f : 150f) * scale;
        /// <summary>Lane B404: a region set's pieces (<c>FloraMacalania</c>); thinned far ground still reads to the room's
        /// edges, so the reach is the bushes' (motes keep their own short reach in the shader).</summary>
        public static float RegionSet(bool high, float scale = Scale) => (high ? 420f : 240f) * scale;
    }

    /// <summary>
    /// Lane B141: holds the game at the first covered update of a room whose foliage is still being set up, so the
    /// picture that the cover (the game's own black fade, or FFXU's loading screen) lifts to already has its grass and
    /// plants. Before B141 a room was shown the moment its map and characters were ready and the foliage set-up
    /// (spread over 16-96 frames since B83) started then: the fade-in ran meanwhile and the plants popped in at about
    /// 80% brightness (bsil00 to bsil02: 16 frames, 364 ms).
    /// <para>
    /// The rule only holds what nobody can see: the room must be fully covered on the frame it is shown. A room that
    /// arrives uncovered (a warp, a cut with no fade) never holds; it reveals its foliage as before. Classic, Foliage
    /// Off, F7-hidden foliage and rooms whose set-up finds nothing never hold (FoliageRuntime is Ready at once or the
    /// set-up is not wanted). <see cref="LimitSeconds"/> caps a broken or slow set-up. Pure (no Unity calls) for the
    /// EditMode tests; <see cref="FoliageRuntime"/> applies each <see cref="Decision"/>.
    /// </para>
    /// </summary>
    public sealed class FoliageRevealHold
    {
        /// <summary>Most a room's foliage may hold the game, seconds (observed set-ups: 140-650 ms wall).</summary>
        public const double DefaultLimitSeconds = 2.0;

        /// <summary>Cover alpha at or above which the screen counts as fully covered (the fade's black is opaque).</summary>
        public const float CoveredAlpha = .98f;

        public enum Decision
        {
            None,
            Hold,
            Release,
            TimedOutRelease,
        }

        public readonly double LimitSeconds;
        private string _room = "";
        private bool _decided;
        private double _since = -1;

        public bool Holding { get; private set; }
        public double LastHoldMs { get; private set; }
        /// <summary>The room the last decision was for (the log and the checks).</summary>
        public string Room => _room;

        public FoliageRevealHold(double limitSeconds = DefaultLimitSeconds) =>
            LimitSeconds = limitSeconds > 0 ? limitSeconds : DefaultLimitSeconds;

        /// <summary>Whether the screen hides the world: the game's fade or the loading screen at full strength.</summary>
        public static bool Covered(float fadeAlpha, bool loadingScreenFull) => loadingScreenFull || fadeAlpha >= CoveredAlpha;

        /// <summary>
        /// One frame's decision, after the shown room (<paramref name="room"/>) is set and FoliageRuntime has stepped.
        /// <paramref name="settingUp"/>: the room's foliage set-up is running (not Ready). <paramref name="covered"/>:
        /// <see cref="Covered"/> this frame. <paramref name="allowed"/>: nothing forbids a hold (no --no-hold, the game
        /// runs, no movie or setup screen over it). A hold starts only on the first frame a room is seen setting up, so a
        /// room seen uncovered never starts one later (the fade-in would freeze half-way).
        /// </summary>
        public Decision Step(string room, bool settingUp, bool covered, bool allowed, double now)
        {
            if (room != _room)
            {
                var stop = Stop(now, timedOut: false);
                if (stop == Decision.None) LastHoldMs = 0;
                _room = room;
                _decided = false;
                if (stop != Decision.None && !(settingUp && covered && allowed))
                {
                    _decided = true;
                    return stop;
                }
            }
            if (Holding)
            {
                if (!settingUp || !allowed) return Stop(now, timedOut: false);
                if (now - _since >= LimitSeconds) return Stop(now, timedOut: true);
                return Decision.None;
            }
            if (_decided) return Decision.None;
            if (!settingUp) { _decided = true; return Decision.None; }
            _decided = true;
            if (!covered || !allowed || room.Length == 0) return Decision.None;
            Holding = true;
            _since = now;
            return Decision.Hold;
        }

        /// <summary>Lets go at once (the view is going away, or a hold was refused).</summary>
        public Decision ForceRelease(double now) => Stop(now, timedOut: false);

        /// <summary>
        /// Lane B427: clears the room decision (when not holding) so a fresh rebuild in the same room (same-room save
        /// reload, or a covered visibility rebuild) can engage a reveal hold cleanly.
        /// </summary>
        public void Reset()
        {
            if (Holding) return;
            _room = "";
            _decided = false;
        }

        private Decision Stop(double now, bool timedOut)
        {
            if (!Holding) return Decision.None;
            Holding = false;
            LastHoldMs = _since >= 0 ? Math.Max(0, (now - _since) * 1000.0) : 0;
            _since = -1;
            return timedOut ? Decision.TimedOutRelease : Decision.Release;
        }
    }

    /// <summary>Lane B427: state-machine verdict for parked pre-battle field foliage while in or leaving a battle.</summary>
    public enum FoliageParkAction
    {
        None,
        StayParked,
        Resume,
        Evict,
    }

    /// <summary>
    /// Lane B427 (foliage-after-battle): pure rules deciding when a field room's built foliage, grass, flora and moss
    /// are parked (hidden, not destroyed) across a battle arena (<c>/btlmap/</c>), resumed intact on the very first
    /// frame back on that field room, or evicted when the pre-battle map is dropped or settings change.
    /// </summary>
    public static class FoliageBattlePark
    {
        public static bool IsFieldRoom(string? room) =>
            !string.IsNullOrEmpty(room) && room.StartsWith("/map/", StringComparison.Ordinal);

        public static bool IsBattleRoom(string? room) =>
            !string.IsNullOrEmpty(room) && room.StartsWith("/btlmap/", StringComparison.Ordinal);

        /// <summary>
        /// Whether to park the current field room's built foliage instead of tearing it down when entering a battle.
        /// </summary>
        public static bool ShouldPark(
            bool legacyRebuild,
            string activeRoom,
            bool activeReady,
            bool hasBuiltLayer,
            bool settingUp,
            bool waitingForVisible,
            string nextRoom,
            string? worldParkedRoom,
            bool worldParkedPartsMatch,
            bool buildConfigMatches) =>
            !legacyRebuild
            && buildConfigMatches
            && IsFieldRoom(activeRoom)
            && activeReady
            && hasBuiltLayer
            && !settingUp
            && !waitingForVisible
            && IsBattleRoom(nextRoom)
            && worldParkedRoom == activeRoom
            && worldParkedPartsMatch;

        /// <summary>
        /// Per-frame transition while foliage is parked for a battle: resume immediately when returning to the exact
        /// parked field instance, stay parked while the battle runs and the field map remains parked, or evict on any
        /// other room, fresh reload, parked-map eviction, look switch (F7), quit, save load, or build-configuration change.
        /// </summary>
        public static FoliageParkAction StepParked(
            string parkedRoom,
            string currentRoom,
            bool currentPartsMatchParked,
            string? worldParkedRoom,
            bool worldParkedPartsMatch,
            bool buildConfigMatches,
            bool lookMatches = true,
            bool gameRunning = true,
            bool loadOrTitleActive = false,
            bool anyLayerWanted = true)
        {
            if (!buildConfigMatches || !lookMatches || !gameRunning || loadOrTitleActive || !anyLayerWanted
                || string.IsNullOrEmpty(parkedRoom))
                return FoliageParkAction.Evict;
            if (currentRoom == parkedRoom && currentPartsMatchParked) return FoliageParkAction.Resume;
            if (IsBattleRoom(currentRoom) && worldParkedRoom == parkedRoom && worldParkedPartsMatch)
                return FoliageParkAction.StayParked;
            return FoliageParkAction.Evict;
        }

        /// <summary>
        /// Lane B427 review: while a save load or Quit-to-Start-Screen is waiting to leave a battle/menu
        /// (<paramref name="loadAsked"/>) or the queued load is mid-map-change (<paramref name="loadActive"/> &amp;&amp;
        /// <paramref name="mapLoading"/>), skip building foliage for the transient room being abandoned.
        /// </summary>
        public static bool ShouldDeferBuildForLoad(bool loadAsked, bool loadActive, bool mapLoading) =>
            loadAsked || (loadActive && mapLoading);

        /// <summary>
        /// Lane B427 review: true only while Battle Results is actively open and awaiting player input (never during its
        /// closing states or translucent <c>GlassFade</c> tail). Only interactive results may defer <see cref="FoliageRevealHold"/>;
        /// once Results starts closing, reveal-hold and black-cover latching run normally so cold returns cannot pop in late.
        /// </summary>
        public static bool IsInteractiveResults(bool battleEndOpen, bool battleEndClosing, bool viewBackdropOpen, bool viewCovering = false) =>
            (battleEndOpen && !battleEndClosing) || viewBackdropOpen;

        /// <summary>
        /// Lane B427 review: when visibility-settle wait held <c>ScreenFilterView.HoldBlack</c> over a cold return,
        /// hand that opaque black cover straight into <see cref="FoliageRevealHold"/> on the frame setup begins so a
        /// fast fade (e.g. at 3x speed) cannot uncover the room before foliage is ready.
        /// </summary>
        public static bool ShouldContinueWaitBlackCover(bool waitHeldBlack, string waitHeldRoom, string currentRoom, bool foliageShown) =>
            waitHeldBlack && foliageShown && currentRoom.Length > 0 && waitHeldRoom == currentRoom;

        /// <summary>
        /// Lane B427 review: reset <see cref="FoliageRevealHold"/> before starting a fresh build when either the room
        /// matches the previous room (same-room reload) or <see cref="FoliageRevealHold"/> already decided on
        /// <paramref name="nextRoom"/> (e.g. a transient room frame seen while leaving battle for a same-room load).
        /// </summary>
        public static bool ShouldResetRevealHoldOnBuild(string previousRoom, string revealHoldRoom, string nextRoom) =>
            nextRoom.Length > 0 && (nextRoom == previousRoom || nextRoom == revealHoldRoom);
    }
}
