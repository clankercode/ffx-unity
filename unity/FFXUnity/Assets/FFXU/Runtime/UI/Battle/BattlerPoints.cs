// FFXU (lane B146, follow-smooth): where a battler is drawn this frame, for everything put over it on the screen.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B146: the one place a battler's screen followers (the Lua mods' follow windows and
    /// <c>ffxu.state.battlers[i].x/y</c>) take its head from. The game's points (its head point, point 1 of the
    /// model's table as <c>MsGetChrHeadPos</c> reads it, and its position) change once per game update, while the
    /// models and the camera are drawn blended between the last two updates at <see cref="GameStateView.Alpha"/>
    /// (lanes B27, B36): a follower placed on the game's point stepped at the game's rate and trailed its model.
    /// Here the head point's offset from the bone it hangs on (the table's element, in that bone's local frame as
    /// <c>Ch_OptposCalc</c> computes it) is read on updates where the battle view matches a snapshot and then applied
    /// to the drawn bone each frame (<see cref="StateView3D.DrawnBone"/>; a ragdoll's own, else blended between the
    /// two updates at the models' alpha). Keeping the offset in bone-local coordinates survives update-skipped blends
    /// and battle-view updates that run ahead of the drawn snapshot (at ×2/×4); a model without that bone is carried
    /// by its drawn body place. At a cut, a warp or a new character nothing is blended.
    /// </summary>
    internal static class BattlerPoints
    {
        /// <summary>For the measurements (<c>--follow-legacy</c>): the game's newest points, unblended (the old way).</summary>
        internal static bool Legacy { get; set; } = GameSettings.Flag("follow-legacy");

        internal readonly struct HeadSpec
        {
            public readonly int Element, Kind;
            public HeadSpec(int element, int kind) { Element = element; Kind = kind; }
        }

        private readonly struct CachedOffset
        {
            public readonly ushort Slot, Id;
            public readonly string Model;
            public readonly Vector3 Local;
            public CachedOffset(ushort slot, ushort id, string model, Vector3 local)
            { Slot = slot; Id = id; Model = model; Local = local; }
            public bool Matches(Actor a) =>
                Slot == a.Slot && Id == a.Id && string.Equals(Model, a.Model, StringComparison.Ordinal);
        }

        /// <summary>The head point's element and kind per game model ("m009"): Element -1 when its table has no point 1.</summary>
        private static readonly Dictionary<string, HeadSpec> HeadSpecs = new Dictionary<string, HeadSpec>();

        /// <summary>Per battler index: the head point's bone-local offset from the last update where battle view matched a snapshot.</summary>
        private static readonly Dictionary<int, CachedOffset> LocalOffsets = new Dictionary<int, CachedOffset>();

        /// <summary>Per battler index: the head point's body-relative offset (fallback for models without a posed head bone).</summary>
        private static readonly Dictionary<int, CachedOffset> BodyOffsets = new Dictionary<int, CachedOffset>();

        internal static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        /// <summary>
        /// Where battler <paramref name="index"/>'s head is drawn this frame, in Unity space: the battle view's head
        /// point (<see cref="BattlerInfo.HasHead"/>) carried with its bone (<see cref="DrawnHead"/>), else 14 units over
        /// its drawn body (<see cref="StateView3D.BodyPoint"/>). False when the battler has neither or the point is
        /// non-finite.
        /// </summary>
        internal static bool Head(Snapshot s, int index, out Vector3 at)
        {
            var view = BattleData.Shared.View;
            var info = view.Find(index);
            var a = BattleHudView.ActorOf(s, index);
            if (info is { HasHead: true } h)
            {
                var head = GameStateView.FieldPoint(new Vector3(h.HeadX, h.HeadY, h.HeadZ));
                if (!Finite(head)) { at = default; return false; }
                at = a == null || Legacy ? head : DrawnHead(a, head, view.Update, index);
                if (!Finite(at)) { at = default; return false; }
                return true;
            }
            if (a != null)
            {
                at = (Legacy ? GameStateView.FieldPoint(a.Position) : StateView3D.BodyPoint(a)) + 14f * Vector3.up;
                if (!Finite(at)) { at = default; return false; }
                return true;
            }
            at = default;
            return false;
        }

        /// <summary>
        /// The game's head point <paramref name="head"/> (Unity space, read at game update <paramref name="update"/>)
        /// where <paramref name="a"/>'s model draws it this frame: the point keeps its bone-local offset as the game
        /// computed it on a matched update, and the bone is taken where it is drawn.
        /// </summary>
        internal static Vector3 DrawnHead(Actor a, Vector3 head, uint update, int index = -1)
        {
            var view = GameHost.Instance?.View;
            Actor? before = null;
            float alpha = 1f;
            if (view != null && view.FrameOf(a, out var f)) { before = f.Previous; alpha = f.Alpha; }
            uint curUpdate = view?.Current?.Update ?? 0;
            uint prevUpdate = view?.Previous?.Update ?? 0;
            var spec = HeadSpecOf(a.Model);
            bool drawn = StateView3D.DrawnBone(a.Slot, spec.Element, out var drawnBone);
            bool hasBone = spec.Element >= 0 && spec.Element < a.Bones.Count && Posed(a.Bones[spec.Element].Matrix);
            // avoid the extra Actors()/BodyPoint lookup on the common posed-bone path
            Vector3 body = hasBone ? default : StateView3D.BodyPoint(a);
            return ResolveHead(a, before, curUpdate, prevUpdate, alpha, spec, head, update, index, drawn, drawnBone, body);
        }

        /// <summary>
        /// Pure resolution of a battler's drawn head point from its snapshot pair, attachment point spec, and battle
        /// view head point. Updates <see cref="LocalOffsets"/> / <see cref="BodyOffsets"/> only when
        /// <paramref name="headUpdate"/> matches <paramref name="curUpdate"/> or <paramref name="prevUpdate"/> so a
        /// battle view that raced ahead of the drawn snapshot (at ×2/×4) never bakes bone motion into the offset.
        /// </summary>
        internal static Vector3 ResolveHead(
            Actor a,
            Actor? before,
            uint curUpdate,
            uint prevUpdate,
            float alpha,
            HeadSpec spec,
            Vector3 head,
            uint headUpdate,
            int index,
            bool drawn,
            Vector3 drawnBone,
            Vector3 body)
        {
            bool atCur = curUpdate != 0 && headUpdate == curUpdate;
            bool atBefore = !atCur && before != null && prevUpdate != 0 && headUpdate == prevUpdate;
            bool matched = atCur || atBefore;
            int e = spec.Element;
            if (e >= 0 && e < a.Bones.Count && Posed(a.Bones[e].Matrix))
            {
                var bone = GameStateView.BonePoint(a.World, a.Bones[e].Matrix);
                bool hasBefore = before != null && e < before.Bones.Count && Posed(before.Bones[e].Matrix);
                var old = hasBefore ? GameStateView.BonePoint(before!.World, before.Bones[e].Matrix) : bone;
                var to = drawn ? drawnBone : Vector3.Lerp(old, bone, alpha);
                if (TryBoneBasis(a.World, a.Bones[e].Matrix, out var bCur))
                {
                    bool hasLocal = false;
                    Vector3 localOff = default;
                    if (atCur)
                    {
                        var l = bCur.inverse.MultiplyVector(head - bone);
                        if (Finite(l))
                        {
                            localOff = l;
                            hasLocal = true;
                            if (index >= 0) LocalOffsets[index] = new CachedOffset(a.Slot, a.Id, a.Model, l);
                        }
                    }
                    else if (atBefore && hasBefore && TryBoneBasis(before!.World, before.Bones[e].Matrix, out var bPrevMatch))
                    {
                        var l = bPrevMatch.inverse.MultiplyVector(head - old);
                        if (Finite(l))
                        {
                            localOff = l;
                            hasLocal = true;
                            if (index >= 0) LocalOffsets[index] = new CachedOffset(a.Slot, a.Id, a.Model, l);
                        }
                    }
                    else if (index >= 0 && LocalOffsets.TryGetValue(index, out var cached) && cached.Matches(a))
                    {
                        localOff = cached.Local;
                        hasLocal = true;
                    }
                    else if (spec.Kind != 1)
                    {
                        // Ch_OptposCalc: kind 0 and kind 2 write the bone origin itself (zero offset)
                        localOff = Vector3.zero;
                        hasLocal = true;
                    }
                    if (hasLocal)
                    {
                        var offCur = bCur.MultiplyVector(localOff);
                        if (hasBefore && TryBoneBasis(before!.World, before.Bones[e].Matrix, out var bPrev))
                        {
                            var offPrev = bPrev.MultiplyVector(localOff);
                            return to + BlendOffset(offPrev, offCur, alpha);
                        }
                        return to + offCur;
                    }
                }
                if (matched)
                {
                    var from = atBefore ? old : bone;
                    return to + (head - from);
                }
                return spec.Kind != 1 ? to : to + (head - bone);
            }
            var at = GameStateView.FieldPoint(atBefore && before != null ? before.Position : a.Position);
            if (matched)
            {
                var off = head - at;
                if (index >= 0 && Finite(off)) BodyOffsets[index] = new CachedOffset(a.Slot, a.Id, a.Model, off);
                return body + off;
            }
            if (index >= 0 && BodyOffsets.TryGetValue(index, out var bc) && bc.Matches(a))
                return body + bc.Local;
            return head + (body - at);
        }

        /// <summary>
        /// The 3×3 Unity-space basis of element <paramref name="bone"/> under root <paramref name="root"/>, scaled by
        /// 1000 so a normal-size character's axes are unit length (matching <c>Ch_OptposCalc</c>'s <c>root * local</c>
        /// linear part). False when either matrix is missing, degenerate, or non-finite.
        /// </summary>
        internal static bool TryBoneBasis(float[] root, float[] bone, out Matrix4x4 basis)
        {
            basis = default;
            if (root == null || root.Length < 16 || bone == null || bone.Length < 16) return false;
            Vector3 Col(int r)
            {
                float bx = bone[4 * r], by = bone[4 * r + 1], bz = bone[4 * r + 2];
                return GameStateView.FieldPoint(new Vector3(
                    (bx * root[0] + by * root[4] + bz * root[8]) * 1000f,
                    (bx * root[1] + by * root[5] + bz * root[9]) * 1000f,
                    (bx * root[2] + by * root[6] + bz * root[10]) * 1000f));
            }
            var c0 = Col(0);
            var c1 = Col(1);
            var c2 = Col(2);
            if (!Finite(c0) || !Finite(c1) || !Finite(c2)) return false;
            basis = new Matrix4x4(
                new Vector4(c0.x, c0.y, c0.z, 0f),
                new Vector4(c1.x, c1.y, c1.z, 0f),
                new Vector4(c2.x, c2.y, c2.z, 0f),
                new Vector4(0f, 0f, 0f, 1f));
            float det = basis.determinant;
            return float.IsFinite(det) && Mathf.Abs(det) > 1e-4f;
        }

        /// <summary>Blends two bone-to-head world offsets along the arc when turning, falling back to linear when tiny or opposite.</summary>
        internal static Vector3 BlendOffset(Vector3 a, Vector3 b, float alpha)
        {
            if (alpha <= 0f) return a;
            if (alpha >= 1f) return b;
            float ma = a.sqrMagnitude, mb = b.sqrMagnitude;
            if (ma > 1e-8f && mb > 1e-8f)
            {
                float cos = Vector3.Dot(a, b) / Mathf.Sqrt(ma * mb);
                if (cos > -0.99f) return Vector3.Slerp(a, b, alpha);
            }
            return Vector3.Lerp(a, b, alpha);
        }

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
                if (!float.IsFinite(m[i])) return false;
                if (m[i] != (i % 5 == 0 ? 1f : 0f)) identity = false;
                if (i < 12 && i % 4 != 3 && m[i] != 0f) zero = false;
            }
            return !identity && !zero;
        }

        /// <summary>The bone and kind point 1 hangs on in game model <paramref name="model"/>'s table (read once per model when the game is running).</summary>
        internal static HeadSpec HeadSpecOf(string model)
        {
            if (string.IsNullOrEmpty(model)) return new HeadSpec(-1, 0);
            if (HeadSpecs.TryGetValue(model, out var spec)) return spec;
            if (GameHost.Instance?.Game is not { } game) return new HeadSpec(-1, 0);
            spec = new HeadSpec(-1, 0);
            foreach (var p in game.ClassicCharacterPoints(model))
                if (p.id == 1) { spec = new HeadSpec(p.element, p.kind); break; }
            HeadSpecs[model] = spec;
            return spec;
        }

        /// <summary>The bone point 1 hangs on in game model <paramref name="model"/>'s table (read once per model).</summary>
        internal static int HeadElement(string model) => HeadSpecOf(model).Element;

        /// <summary>For the tests: a model's head element without the game.</summary>
        internal static void SetHeadElementForTest(string model, int element, int kind = 1) =>
            HeadSpecs[model] = new HeadSpec(element, kind);

        /// <summary>For the tests: clear cached model specs and per-battler offsets.</summary>
        internal static void ResetForTest()
        {
            HeadSpecs.Clear();
            LocalOffsets.Clear();
            BodyOffsets.Clear();
        }
    }
}
