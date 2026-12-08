// FFXU (lane B146, follow-smooth): where a battler is drawn this frame, for everything put over it on the screen.
#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B146: the one place a battler's screen followers (the Lua mods' follow windows and
    /// <c>ffxu.state.battlers[i].x/y</c>, the damage numbers, the target hands) take its place from. The game's points
    /// (its head point, point 1 of the model's table as <c>MsGetChrHeadPos</c> reads it, and its position) change once
    /// per game update, while the models and the camera are drawn blended between the last two updates at
    /// <see cref="GameStateView.Alpha"/> (lanes B27, B36): a follower placed on the game's point stepped at the game's
    /// rate and trailed its model. Here the game's point is moved by as much as the bone it hangs on (the table's
    /// element) is drawn away from where the game had it at the update the point was read: the bone is taken where it
    /// is drawn this frame (<see cref="StateView3D.DrawnBone"/>; a ragdoll's own), else blended between the two updates
    /// at the models' alpha; a model without that bone is carried by its drawn body place. At a cut, a warp or a new
    /// character nothing is blended and the game's point is the answer, as before.
    /// </summary>
    internal static class BattlerPoints
    {
        /// <summary>For the measurements (<c>--follow-legacy</c>): the game's newest points, unblended (the old way).</summary>
        internal static bool Legacy { get; set; } = GameSettings.Flag("follow-legacy");

        /// <summary>The head point's element per game model ("m009"): -1 when its table has no point 1.</summary>
        private static readonly Dictionary<string, int> HeadElements = new Dictionary<string, int>();

        /// <summary>
        /// Where battler <paramref name="index"/>'s head is drawn this frame, in Unity space: the battle view's head
        /// point (<see cref="BattlerInfo.HasHead"/>) carried with its bone (<see cref="DrawnHead"/>), else 14 units over
        /// its drawn body (<see cref="StateView3D.BodyPoint"/>). False when the battler has neither.
        /// </summary>
        internal static bool Head(Snapshot s, int index, out Vector3 at)
        {
            var view = BattleData.Shared.View;
            var info = view.Find(index);
            var a = BattleHudView.ActorOf(s, index);
            if (info is { HasHead: true } h)
            {
                var head = GameStateView.FieldPoint(new Vector3(h.HeadX, h.HeadY, h.HeadZ));
                at = a == null || Legacy ? head : DrawnHead(a, head, view.Update, index);
                return true;
            }
            if (a != null)
            {
                at = (Legacy ? GameStateView.FieldPoint(a.Position) : StateView3D.BodyPoint(a)) + 14f * Vector3.up;
                return true;
            }
            at = default;
            return false;
        }

        /// <summary>
        /// The game's head point <paramref name="head"/> (Unity space, read at game update <paramref name="update"/>)
        /// where <paramref name="a"/>'s model draws it this frame: the point keeps its offset from the bone it hangs on
        /// as the game had it at that update, and the bone is taken where it is drawn.
        /// </summary>
        internal static Vector3 DrawnHead(Actor a, Vector3 head, uint update, int index = -1)
        {
            var view = GameHost.Instance?.View;
            Actor? before = null;
            float alpha = 1f;
            if (view != null && view.FrameOf(a, out var f)) { before = f.Previous; alpha = f.Alpha; }
            // the battle view is read once per decoded snapshot, at the game's newest update: mostly the drawn
            // snapshot's (Current), at times the update before (Previous) when the pair moved on in between
            bool atBefore = before != null && view!.Previous is { } ps && view.Current is { } cs
                && update == ps.Update && update != cs.Update;
            int e = HeadElement(a.Model);
            bool drawn = StateView3D.DrawnBone(a.Slot, e, out var drawnBone);
            Vector3? prior = null;
            if (index >= 0 && BoneAt(atBefore ? before! : a, e) is { } from)
            {
                // the point's offset from its bone, kept for the last two updates the battle view was read at: the
                // offset turns with the bone, so between two updates it is blended like the bone (not held)
                var off = head - from;
                if (!Offsets.TryGetValue(index, out var o) || o.Last.Update != update)
                    Offsets[index] = o = (o.Last, (update, off));
                if (!atBefore && view?.Previous is { } prevSnap && o.Prev.Update == prevSnap.Update && o.Prev.Update != 0) prior = o.Prev.Off;
            }
            return Carry(a, before, alpha, e, head, atBefore, drawn, drawnBone, StateView3D.BodyPoint(a), prior);
        }

        /// <summary>Per battler index: the head point's offset from its bone at the last two updates read.</summary>
        private static readonly Dictionary<int, ((uint Update, Vector3 Off) Prev, (uint Update, Vector3 Off) Last)> Offsets =
            new Dictionary<int, ((uint, Vector3), (uint, Vector3))>();

        private static Vector3? BoneAt(Actor a, int element) =>
            element >= 0 && element < a.Bones.Count && Posed(a.Bones[element].Matrix)
                ? GameStateView.BonePoint(a.World, a.Bones[element].Matrix) : (Vector3?)null;

        /// <summary>
        /// The game's point <paramref name="head"/> carried to where it is drawn: by its bone's move from where the game
        /// had it (in <paramref name="a"/>, or in <paramref name="before"/> when the point was read there) to where it is
        /// drawn (<paramref name="drawnBone"/> when <paramref name="drawn"/>, else blended at <paramref name="alpha"/>);
        /// without a posed bone, by the body's move from the game's place to <paramref name="body"/> (its drawn place).
        /// <paramref name="priorOffset"/> (the point's offset from its bone at the update before, when known) blends the
        /// offset at <paramref name="alpha"/> too, so a point that turns about its bone (a head in a swing) does not step.
        /// </summary>
        internal static Vector3 Carry(Actor a, Actor? before, float alpha, int element, Vector3 head, bool atBefore,
            bool drawn, Vector3 drawnBone, Vector3 body, Vector3? priorOffset = null)
        {
            if (element >= 0 && element < a.Bones.Count && Posed(a.Bones[element].Matrix))
            {
                var bone = GameStateView.BonePoint(a.World, a.Bones[element].Matrix);
                bool hasBefore = before != null && element < before.Bones.Count && Posed(before.Bones[element].Matrix);
                var old = hasBefore ? GameStateView.BonePoint(before!.World, before.Bones[element].Matrix) : bone;
                var from = atBefore ? old : bone;
                var to = drawn ? drawnBone : Vector3.Lerp(old, bone, alpha);
                var off = head - from;
                if (!atBefore && hasBefore && priorOffset is { } p) off = Vector3.Lerp(p, off, alpha);
                return to + off;
            }
            var at = GameStateView.FieldPoint(atBefore && before != null ? before.Position : a.Position);
            return head + (body - at);
        }

        /// <summary>A bone matrix the game poses: neither the identity (unposed) nor zero (hidden).</summary>
        internal static bool Posed(float[] m)
        {
            if (m == null || m.Length < 16) return false;
            bool identity = true, zero = true;
            for (int i = 0; i < 16; i++)
            {
                if (m[i] != (i % 5 == 0 ? 1f : 0f)) identity = false;
                if (i < 12 && i % 4 != 3 && m[i] != 0f) zero = false;
            }
            return !identity && !zero;
        }

        /// <summary>The bone point 1 hangs on in game model <paramref name="model"/>'s table (read once per model).</summary>
        internal static int HeadElement(string model)
        {
            if (string.IsNullOrEmpty(model)) return -1;
            if (HeadElements.TryGetValue(model, out int element)) return element;
            element = -1;
            if (GameHost.Instance?.Game is { } game)
                foreach (var p in game.ClassicCharacterPoints(model))
                    if (p.id == 1) { element = p.element; break; }
            HeadElements[model] = element;
            return element;
        }

        /// <summary>For the tests: a model's head element without the game.</summary>
        internal static void SetHeadElementForTest(string model, int element) => HeadElements[model] = element;
    }
}
