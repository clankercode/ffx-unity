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
            if (!WalkModel.Chosen)
            {
                _walkGate.Reset();
                WalkModel.Report("", "", WalkModel.StatusOff);
                return;
            }
            bool battle = IsBattleSnapshot(s) || UI.MessageView.IsBlitzEvent(s.World.Event);
            bool on = _walkGate.Step(SceneHold.PlayerControl(s.World), battle, s.World.MapChange, view.Cut, s.World.Level);
            Actor? leader = null;
            foreach (var f in view.Actors())
                if (f.Actor.Player && f.Actor.Model.Length > 0) { leader = f.Actor; break; }
            if (leader == null) { WalkModel.Report("", "", battle ? WalkModel.StatusBattle : WalkModel.StatusStory); return; }
            string story = leader.Model;
            if (battle) { WalkModel.Report(story, story, WalkModel.StatusBattle); return; }
            if (!on || !WalkModel.IsSwappableLeader(story)) { WalkModel.Report(story, story, WalkModel.StatusStory); return; }

            var detail = Looks.ModelDetail.ModelDetailSettings.HighDetailFieldEnabled;
            bool classic = Looks.LiveLook.Classic;
            bool x2 = WalkModel.ChoiceNeedsX2 && Looks.ModelDetail.ModelDetailSettings.X2ArchiveAvailable;
            string? visual = WalkModel.Visual(story, detail, classic, x2);
            // an outfit the library could not import falls back to the member's own clothes, as the outfit setting does
            if (visual != null && _library.Failed("chr", visual))
                visual = WalkModel.Visual(story, detail, classic, x2, outfitFailed: true);
            if (visual == null || _library.Failed("chr", visual))
            { WalkModel.Report(story, story, WalkModel.StatusStory); return; }

            string key = PoolKeyOf(story, visual);
            if (Ready(leader.Slot, key, story, visual, out string status))
            {
                _walkSlot = leader.Slot;
                _walkVisual = visual;
                WalkModel.Report(story, visual, WalkModel.StatusShown);
                return;
            }
            // a change of choice keeps the last walker until the new one is ready (no frame of the story's Tidus between)
            if (slot == leader.Slot && previous.Length > 0 && WalkModel.IsCrossCharacter(story, previous)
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
