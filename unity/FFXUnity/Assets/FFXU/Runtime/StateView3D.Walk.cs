// FFXU (lane B483, walk-model-mod): which model the field leader is drawn as this frame. The rules (who, which model,
// when the story's Tidus comes back) are WalkModel's; this part only decides readiness so the leader never vanishes:
// the chosen model is drawn once an instance of it is posed and waiting, and until then the game's own stays.
#nullable enable
using FFXU.Api;
using Snapshot = FFXU.Api.Snapshot;

namespace FFXU.Runtime
{
    public sealed partial class StateView3D
    {
        private readonly WalkModel.Gate _walkGate = new WalkModel.Gate();
        /// <summary>Lane B541: the slot the player was last flagged on in this room (-1: none yet), and that room.</summary>
        private int _leaderSlot = -1;
        private string _leaderRoom = "";
        /// <summary>The leader's slot drawn as <see cref="_walkVisual"/> this frame (-1: none).</summary>
        private int _walkSlot = -1;
        private string _walkVisual = "";

        /// <summary>Self-check (<c>--selftest-walk-model</c>): the slot drawn as another model this frame, or -1.</summary>
        internal int WalkSlotForTest => _walkSlot;

        /// <summary>Self-check: the pool key of the instance on <paramref name="slot"/>, or null.</summary>
        internal string? PoolKeyForTest(ushort slot) =>
            _actors.TryGetValue(slot, out var n) && n.Instance != null ? n.PoolKey : null;

        /// <summary>
        /// Picks the walking model for this frame (<see cref="VisualOf"/> reads it). Called once per frame before the
        /// room's actors are matched to instances, so every caller this frame agrees on the leader's model.
        /// </summary>
        private void DecideWalk(GameStateView view, Snapshot s)
        {
            int slot = _walkSlot;
            string previous = _walkVisual;
            _walkSlot = -1;
            _walkVisual = "";
            if (_library == null) return;
            bool chosen = WalkModel.Chosen;
            if (!chosen) _walkGate.Reset();
            // nothing chosen and no walker left on the leader: nothing to do (the mod off costs nothing)
            if (!chosen && previous.Length == 0)
            {
                _walkHeld = 0;
                WalkModel.Report("", "", WalkModel.StatusOff);
                return;
            }
            bool battle = IsBattleSnapshot(s) || UI.MessageView.IsBlitzEvent(s.World.Event);
            bool control = SceneHold.PlayerControl(s.World);
            // review (B483): mini-games (blitzball's maps, the Jecht Shot, chocobo and other timed games, the conveyor)
            // draw the game's own leader, as battle does; read only while a choice is made. Lane B525:
            // WalkModel.IsMinigame excludes the Thunder Plains lightning dodge (plain field walking).
            bool minigame = chosen && !battle && GameHost.Instance?.Game is { } game && WalkModel.IsMinigame(game.MinigameState());
            Actor? leader = null;
            foreach (var f in view.Actors())
                if (f.Actor.Player && f.Actor.Model.Length > 0) { leader = f.Actor; break; }
            // Lane B541: every event that takes control clears the player flag while its actor stays on its slot, so
            // the leader is also the actor on the slot the player was last flagged on. Another room starts over: until
            // the player controls the leader there, its opening scene draws the story's own leader as before.
            if (!string.Equals(_leaderRoom, s.World.Level, System.StringComparison.Ordinal)) { _leaderRoom = s.World.Level; _leaderSlot = -1; }
            if (leader != null) _leaderSlot = leader.Slot;
            else if (_leaderSlot >= 0)
                foreach (var f in view.Actors())
                    if (f.Actor.Slot == _leaderSlot && f.Actor.Model.Length > 0) { leader = f.Actor; break; }
            // Lane B541: a story scene (the script directs the shot: a camera cut or a fade while the player has no
            // control) is the only control-loss that puts Tidus back. Talks, chests, save spheres, shops and other
            // interactions keep the walker; windows and motions no longer tell them apart (the census found the same
            // shape in all of them). The gate counts game updates, not drawn frames.
            bool on = chosen && _walkGate.Step(control, battle, s.World.MapChange, s.World.Level, minigame, view.Cut,
                s.World.Fading, s.Update);
            if (leader == null)
            {
                _walkHeld = 0;
                WalkModel.Report("", "", !chosen ? WalkModel.StatusOff : battle ? WalkModel.StatusBattle : WalkModel.StatusStory);
                return;
            }
            string story = leader.Model;
            if (battle) { _walkHeld = 0; WalkModel.Report(story, story, WalkModel.StatusBattle); return; }
            if (!on || !WalkModel.IsSwappableLeader(story))
            {
                if (!HoldWalker(leader.Slot, slot, story, previous))
                    WalkModel.Report(story, story, !chosen ? WalkModel.StatusOff : minigame ? WalkModel.StatusMinigame : WalkModel.StatusStory);
                return;
            }

            var detail = Looks.ModelDetail.ModelDetailSettings.HighDetailFieldEnabled;
            bool classic = Looks.LiveLook.Classic;
            bool x2 = WalkModel.ChoiceNeedsX2 && Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable;
            string? visual = WalkModel.Visual(story, detail, classic, x2);
            // an outfit the library could not import falls back to the member's own clothes, as the outfit setting does
            if (visual != null && _library.Failed("chr", visual))
                visual = WalkModel.Visual(story, detail, classic, x2, outfitFailed: true);
            if (visual == null || _library.Failed("chr", visual))
            {
                if (!HoldWalker(leader.Slot, slot, story, previous)) WalkModel.Report(story, story, WalkModel.StatusStory);
                return;
            }
            _walkHeld = 0;

            string key = PoolKeyOf(story, visual);
            if (Ready(leader.Slot, key, story, visual, out string status))
            {
                _walkSlot = leader.Slot;
                _walkVisual = visual;
                WalkModel.Report(story, visual, WalkModel.StatusShown);
                // control is gone (a talk, a chest, a scene starting): the story's own leader is made ready now, so
                // the cut that hands the leader back finds it posed
                if (!control) StageStory(story);
                return;
            }
            // a change of choice keeps the last walker until the new one is ready (no frame of the story's Tidus between)
            if (slot == leader.Slot && WalkModel.IsWalkerOf(story, previous)
                && _actors.TryGetValue(leader.Slot, out var held) && held.Instance != null
                && held.PoolKey == PoolKeyOf(story, previous))
            {
                _walkSlot = slot;
                _walkVisual = previous;
                WalkModel.Report(story, previous, status);
                return;
            }
            WalkModel.Report(story, story, status);
        }

        /// <summary>Frames the walker has been kept on the leader while the story's model loads (<see cref="HoldWalker"/>).</summary>
        private int _walkHeld;

        /// <summary>
        /// Review (B483): the choice no longer applies, but the leader's slot still holds the walker. It stays drawn
        /// (and the story's model is staged) until the story's model is posed and waiting, so the leader never shows as
        /// an empty node (<see cref="WalkModel.KeepsWalker"/>). True when the walker is kept this frame.
        /// </summary>
        private bool HoldWalker(ushort leaderSlot, int slot, string story, string previous)
        {
            string? walkerKey = previous.Length > 0 ? WalkModel.PoolKey(story, previous) : null;
            bool walkerOnSlot = slot == leaderSlot && walkerKey != null
                && _actors.TryGetValue(leaderSlot, out var held) && held.Instance != null && held.PoolKey == walkerKey;
            string storyVisual = VisualModelOf(story, false);
            string storyKey = PoolKeyOf(story, storyVisual);
            bool storyReady = !walkerOnSlot
                || _actors.TryGetValue(leaderSlot, out var n) && n.Instance != null && n.PoolKey == storyKey
                || Available(storyKey) > 0;
            bool storyFailed = Unreadable(storyKey, storyVisual) || _library!.Failed("chr", storyVisual);
            if (!WalkModel.KeepsWalker(false, walkerOnSlot, storyReady, storyFailed, _walkHeld))
            {
                _walkHeld = 0;
                return false;
            }
            StageStory(story);
            _walkHeld++;
            _walkSlot = leaderSlot;
            _walkVisual = previous;
            WalkModel.Report(story, previous, WalkModel.StatusLoading);
            return true;
        }

        /// <summary>
        /// Review (B483): starts one posed instance of the story's own model for the leader <paramref name="story"/>
        /// (as the room's preparation does) unless one waits or is on its way. A room entered with the walker never
        /// made one.
        /// </summary>
        private void StageStory(string story)
        {
            string visual = VisualModelOf(story, false);
            string key = PoolKeyOf(story, visual);
            if (_staging.Count > 0) DrainStaging();
            if (Available(key) > 0 || Inflight(key) > 0 || Unreadable(key, visual)) return;
            var asset = _library!.Load("chr", visual);
            if (asset is not { IsCompletedSuccessfully: true, Result: not null }) return;
            bool swapped = !string.Equals(story, visual, System.StringComparison.OrdinalIgnoreCase);
            if (swapped && _library.Path("chr", story, quiet: true) == null && !_library.Failed("chr", story)) return;
            StartStage(key, asset.Result, swapped && !CanonicalSwap(story, visual));
        }

        /// <summary>
        /// True when slot <paramref name="slot"/> can draw <paramref name="key"/> this frame without an empty node:
        /// it already holds one, or a posed instance waits in the pool or the staged list. Otherwise one is staged
        /// (one at a time) and <paramref name="status"/> says why it is not drawn yet.
        /// </summary>
        private bool Ready(ushort slot, string key, string gameModel, string visual, out string status)
        {
            status = WalkModel.StatusLoading;
            if (_actors.TryGetValue(slot, out var n) && n.PoolKey == key && n.Instance != null) return true;
            if (_staging.Count > 0) DrainStaging();
            if (Available(key) > 0) return true;
            if (Inflight(key) > 0) return false;
            var asset = _library!.Load("chr", visual);
            if (asset is { IsCompleted: true } && (!asset.IsCompletedSuccessfully || asset.Result == null))
            { status = WalkModel.StatusStory; return false; }
            if (asset is not { IsCompletedSuccessfully: true, Result: not null }) return false;
            // both skeletons' rig maps are needed to pose one character's model from another's skeleton
            string? gamePath = _library.Path("chr", gameModel, quiet: true);
            string? shownPath = _library.Path("chr", visual, quiet: true);
            if (gamePath == null || shownPath == null) return false;
            if (Animation.RigMaps.For(gameModel, gamePath) == null || Animation.RigMaps.For(visual, shownPath) == null)
            { status = WalkModel.StatusNoRig; return false; }
            StartStage(key, asset.Result, drapeCloth: false);
            return false;
        }
    }
}
