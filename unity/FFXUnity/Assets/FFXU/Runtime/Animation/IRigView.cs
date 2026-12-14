// FFXU (lane B166, anim-rig-seam): the one seam every bone reader reads through (spec 2026-12-07 §4.5, §4.7).
// Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// What a reader may ask of a drawn character's rig: a bone by canonical name, a socket's frame by name (§4.5), the
    /// shown model's skinned renderers, and the classic answers the readers used before the seam (the game's element
    /// poses, the elements the skin follows, the driven bones). Classic and Remastered without a replacement answer with
    /// a pure read over <see cref="StateView3D.BoneDriver"/> (no rig map read, nothing built): <see cref="Mapped"/> is false
    /// and the named lookups find nothing, so each reader keeps today's path and numbers. A replacement (or
    /// <c>--rig-seam=identity</c>) answers by name from the rig maps.
    /// </summary>
    internal interface IRigView
    {
        /// <summary>True when the rig maps answer the named lookups (a replacement): readers take their named path.</summary>
        bool Mapped { get; }
        /// <summary>True when a non-classic replacement model is shown (e.g. stand-in or pack model): classic-only passes like LoopSubdivider and PS2 vertex cloth skip it.</summary>
        bool IsReplacement { get; }
        /// <summary>The shown model's instance root transform (null while no instance is attached).</summary>
        Transform? RootTransform { get; }
        /// <summary>The game model's map (what the snapshot's elements mean); null in classic.</summary>
        RigMap? GameMap { get; }
        /// <summary>The shown model's map; null in classic.</summary>
        RigMap? ShownMap { get; }

        /// <summary>The shown model's node for canonical bone <paramref name="name"/> (null: none, or classic).</summary>
        Transform? Bone(string name);
        /// <summary>The posed node for socket <paramref name="socket"/> or canonical bone <paramref name="bone"/> (null: none, or classic).</summary>
        Transform? PosedSocketNode(string socket, string bone);
        /// <summary>The nodes of chain <paramref name="name"/> on the shown model, root first (none in classic).</summary>
        int ChainNodes(string name, List<Transform> into);
        /// <summary>Socket <paramref name="name"/>'s frame in the world as drawn this frame (false: none, or classic).</summary>
        bool SocketFrame(string name, out Vector3 position, out Quaternion rotation);

        /// <summary>The shown model's skinned renderers, added to <paramref name="into"/>; how many were added.</summary>
        int SkinnedRenderers(List<SkinnedMeshRenderer> into);
        /// <summary>
        /// Which of the game's <paramref name="count"/> elements the shown skin follows (the classic camera's size and eye:
        /// the snapshot sends every element, and attach and effect points can stand well above the head). Null while the
        /// model has no skin. Allocates: callers keep the answer per model.
        /// </summary>
        bool[]? SkinnedElements(int count);
        /// <summary>The driven bones in a <c>BodyOverride</c>'s order (<see cref="StateView3D.Skeleton"/>).</summary>
        bool Skeleton(List<Transform> bones, List<int> parents, List<int> elements, List<Matrix4x4> rests);
        /// <summary>
        /// The game's pose at the newest update in <see cref="Skeleton"/>'s bone order (each bone in its parent's space;
        /// on a replacement, the retargeted pose of the shown skeleton so a recorded run cycle feeds back cleanly).
        /// </summary>
        bool GamePose(Vector3[] position, Quaternion[] rotation, Vector3[] scale);
        /// <summary>The bone or rigid part nearest the root that the game poses this update (<see cref="StateView3D.PosedPart"/>).</summary>
        Transform? PosedPart(Actor a);
        /// <summary>
        /// Where the game has element <paramref name="element"/> in the world, blended as drawn (today's
        /// <see cref="StateView3D.GameBonePose"/>): ragdolls and their grips stay in the game skeleton's space whatever
        /// is shown (spec §4.5).
        /// </summary>
        bool GameElementPose(Actor a, Actor? previous, float alpha, int element, out Vector3 position, out Quaternion rotation);
        /// <summary>
        /// The index in <paramref name="bodyElements"/> of the driven bone that holds a prop bound to game element
        /// <paramref name="element"/> (-1 when none matches directly and callers should pick the nearest bone).
        /// </summary>
        int BoneIndexForElement(int element, IReadOnlyList<int> bodyElements);
        /// <summary>
        /// The grip of a held weapon (its root at <paramref name="gameWeaponPos"/>/<paramref name="gameWeaponRot"/> in the
        /// game's pose) expressed in <paramref name="handBone"/>'s frame: on Classic, the game element's frame; on a
        /// replacement, carried onto the shown socket/bone so the grip matches <c>PlaceOnSockets</c> even when taken up
        /// while lying on the floor.
        /// </summary>
        bool RagdollGameGrip(Actor holder, Actor? previous, float alpha, int parentBone, int handElement,
            Transform handBone, Vector3 gameWeaponPos, Quaternion gameWeaponRot, out Vector3 gripAt, out Quaternion gripTurn);
        /// <summary>
        /// Where a held weapon lands once handed back to the game (un-overridden pose at the game's root): on Classic,
        /// the game's own weapon placement unchanged; on a replacement, carried onto the shown model's pre-override socket.
        /// </summary>
        bool WeaponReturnTarget(Actor holder, Actor? previous, float alpha, int parentBone,
            Vector3 gameWeaponPos, Quaternion gameWeaponRot, out Vector3 targetPos, out Quaternion targetRot);
    }

    /// <summary>How the seam is driven this session.</summary>
    internal static class RigSeam
    {
        /// <summary>
        /// <c>--rig-seam=identity</c> (Remastered only, for the checks until content packs exist): every character is
        /// shown through its own rig map, as a replacement would be, so the named paths (sockets, Head, feet, Hips,
        /// eyelid chains) run live against the classic numbers. Off: no map is read for this.
        /// </summary>
        public static bool Identity => _identity ??= string.Equals(GameSettings.Arg("rig-seam"), "identity", StringComparison.OrdinalIgnoreCase);
        private static bool? _identity;
        internal static void SetIdentityForTest(bool? on) => _identity = on;

        /// <summary>Where the game's element <paramref name="element"/> is named in <paramref name="name"/>: a socket on it
        /// first (gd-ffx's AttachMap), else a bone mapped onto it; empty when neither is.</summary>
        public static string NameOn(RigMap map, int element)
        {
            string s = map.SocketOn(element);
            return s.Length > 0 ? s : map.BoneOn(element);
        }

        /// <summary>The element <paramref name="name"/> (a socket or a bone) is on in <paramref name="map"/>, or -1.</summary>
        public static int ElementOf(RigMap map, string name)
        {
            if (map.TrySocket(name, out var s)) return s.Element;
            return map.TryBone(name, out var b) ? b.Element : -1;
        }
    }

    /// <summary>
    /// Lane B173: lightweight zero-allocation counters recording which §2.3 readers went through <see cref="IRigView"/>
    /// (total and mapped/replacement reads) for live verification and self-tests.
    /// </summary>
    internal static class RigReadAudit
    {
        public static int RagdollModels, RagdollModelsMapped;
        public static int RagdollGrips, RagdollGripsMapped;
        public static int RagdollRuns, RagdollRunsMapped;
        public static int ClothChainUpdates, ClothChainGameUpdates, ClothChainPhysicsUpdates;
        public static int PortraitHeads, PortraitHeadsMapped;
        public static int PortraitBodies, PortraitBodiesMapped;
        public static int BodySamplers, BodySamplersMapped;
        public static int LoopSubdividerSkipped;
        public static int CameraEyesMapped, GroundShadowsMapped, SocketsPlaced;

        public static void NoteRagdollModel(bool mapped) { RagdollModels++; if (mapped) RagdollModelsMapped++; }
        public static void NoteRagdollGrip(bool mapped) { RagdollGrips++; if (mapped) RagdollGripsMapped++; }
        public static void NoteRagdollRun(bool mapped) { RagdollRuns++; if (mapped) RagdollRunsMapped++; }
        public static void NoteClothChain(bool gameMode)
        {
            ClothChainUpdates++;
            if (gameMode) ClothChainGameUpdates++; else ClothChainPhysicsUpdates++;
        }
        public static void NotePortraitHead(bool mapped) { PortraitHeads++; if (mapped) PortraitHeadsMapped++; }
        public static void NotePortraitBody(bool mapped) { PortraitBodies++; if (mapped) PortraitBodiesMapped++; }
        public static void NoteBodySampler(bool mapped) { BodySamplers++; if (mapped) BodySamplersMapped++; }
        public static void NoteLoopSubdividerSkipped() { LoopSubdividerSkipped++; }
        public static void NoteCameraEyeMapped() { CameraEyesMapped++; }
        public static void NoteGroundShadowMapped() { GroundShadowsMapped++; }
        public static void NoteSocketPlaced() { SocketsPlaced++; }

        public static void Reset()
        {
            RagdollModels = RagdollModelsMapped = 0;
            RagdollGrips = RagdollGripsMapped = 0;
            RagdollRuns = RagdollRunsMapped = 0;
            ClothChainUpdates = ClothChainGameUpdates = ClothChainPhysicsUpdates = 0;
            PortraitHeads = PortraitHeadsMapped = 0;
            PortraitBodies = PortraitBodiesMapped = 0;
            BodySamplers = BodySamplersMapped = 0;
            LoopSubdividerSkipped = 0;
            CameraEyesMapped = GroundShadowsMapped = SocketsPlaced = 0;
        }

        public static string Summary() =>
            $"rig-readers: ragdollModels={RagdollModels}(mapped={RagdollModelsMapped}) ragdollGrips={RagdollGrips}(mapped={RagdollGripsMapped}) "
            + $"ragdollRuns={RagdollRuns}(mapped={RagdollRunsMapped}) clothChains={ClothChainUpdates}(game={ClothChainGameUpdates},phys={ClothChainPhysicsUpdates}) "
            + $"portraitHeads={PortraitHeads}(mapped={PortraitHeadsMapped}) portraitBodies={PortraitBodies}(mapped={PortraitBodiesMapped}) "
            + $"bodySamplers={BodySamplers}(mapped={BodySamplersMapped}) loopSkipped={LoopSubdividerSkipped} "
            + $"cameraEyesMapped={CameraEyesMapped} groundShadowsMapped={GroundShadowsMapped} sockets={SocketsPlaced}";
    }

    /// <summary>
    /// The named side of the seam: a shown model read through its rig map, the game's elements through the game model's.
    /// Built once per attached instance, only for a replacement (or <see cref="RigSeam.Identity"/>); never in Classic.
    /// </summary>
    internal sealed class RigMappedView : IRigView
    {
        private readonly ClassicRigView _classic;
        private readonly Dictionary<int, Transform> _nodes;
        private readonly Dictionary<string, Transform> _bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
        // the named element each unnamed (or unposed) game element rides, picked once (no flipping between frames)
        private readonly Dictionary<int, (string Name, int Element)> _via = new Dictionary<int, (string, int)>();

        public bool Mapped => true;
        public bool IsReplacement => false;
        public Transform? RootTransform => _classic.RootTransform;
        public RigMap? GameMap { get; }
        public RigMap? ShownMap { get; }
        public RigMap Game => GameMap!;
        public RigMap Shown => ShownMap!;

        private RigMappedView(ClassicRigView classic, RigMap game, RigMap shown, Dictionary<int, Transform> nodes)
        {
            _classic = classic; GameMap = game; ShownMap = shown; _nodes = nodes;
            foreach (var b in shown.Bones)
                if (nodes.TryGetValue(b.Element, out var t)) _bones[b.Name] = t;
        }

        /// <summary>The view over <paramref name="root"/>'s skeleton nodes (<c>SkeletonNode_&lt;element&gt;</c>), or null
        /// when the shown model has none of its map's bones (it then keeps its classic path).</summary>
        public static RigMappedView? Create(ClassicRigView classic, RigMap game, RigMap shown, Transform root)
        {
            var nodes = new Dictionary<int, Transform>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!StateView3D.BoneDriver.TryParseSkeletonElement(t.name, out int e, out bool isPrimary)) continue;
                if (!nodes.TryGetValue(e, out var existing))
                    nodes.Add(e, t);
                else if (isPrimary && (!StateView3D.BoneDriver.TryParseSkeletonElement(existing.name, out _, out bool existingPrimary) || !existingPrimary))
                    nodes[e] = t;
            }
            foreach (var b in shown.Bones)
                if (nodes.ContainsKey(b.Element)) return new RigMappedView(classic, game, shown, nodes);
            return null;
        }

        public Transform? Bone(string name) => _bones.TryGetValue(name, out var t) ? t : null;

        /// <summary>The shown model's node for its own element <paramref name="element"/> (null: none).</summary>
        public Transform? Node(int element) => _nodes.TryGetValue(element, out var t) ? t : null;

        /// <summary>
        /// The node a reader that keeps a transform (the shadow's feet) follows for socket <paramref name="socket"/>: the
        /// socket's element node when the bone driver poses it, else the posed bone <paramref name="bone"/> (null: none).
        /// The same rule as <see cref="SocketFrame"/>: an attach point no skin follows sits at rest under its parent.
        /// </summary>
        public Transform? PosedSocketNode(string socket, string bone)
        {
            if (Shown.TrySocket(socket, out var s) && _nodes.TryGetValue(s.Element, out var node) && IsPosed(node)) return node;
            return Bone(bone) is { } b && IsPosed(b) ? b : null;
        }

        public int ChainNodes(string name, List<Transform> into)
        {
            int before = into.Count;
            foreach (int e in Shown.ChainElements(name))
                if (_nodes.TryGetValue(e, out var t)) into.Add(t);
            return into.Count - before;
        }

        /// <summary>
        /// Socket <paramref name="name"/>'s frame: its element's node moved by its offset, when the bone driver poses that
        /// node; else the bone of the same name. An attach point no skin follows (Weapon.R, often Head on props) is never
        /// posed by the driver and would sit at rest under its parent.
        /// </summary>
        public bool SocketFrame(string name, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            if (Shown.TrySocket(name, out var s) && _nodes.TryGetValue(s.Element, out var node) && IsPosed(node))
            {
                position = node.TransformPoint(RigMap.NodeOffset(s.Offset));
                rotation = node.rotation;
                return true;
            }
            if (Bone(name) is { } bone && IsPosed(bone)) { position = bone.position; rotation = bone.rotation; return true; }
            return false;
        }

        /// <summary>
        /// The shown model's frame for the game's element <paramref name="gameElement"/> (gd-ffx's AttachMap rule), in the
        /// element's own frame (not its socket's), so a grip measured against the game's element carries over: the socket
        /// or bone the game map names on it, on the shown model, moved back by the game socket's offset; else the named
        /// element it rides ("via": its nearest named ancestor when the shown skeleton is the game's, else the
        /// nearest named element in the game's pose, picked once), carried by its relation to the element in the game's
        /// pose this update. Only posed shown nodes count (attach points are not skin joints).
        /// </summary>
        public bool ElementFrame(Actor holder, Actor? previous, float alpha, int gameElement, out Matrix4x4 frame)
        {
            frame = Matrix4x4.identity;
            string name = RigSeam.NameOn(Game, gameElement);
            if (name.Length > 0 && NamedElementFrame(name, out frame)) return true;
            if (!_via.TryGetValue(gameElement, out var via))
            {
                via = PickVia(holder, previous, alpha, gameElement);
                if (via.Element < 0) return false;
                _via[gameElement] = via;
            }
            if (!NamedElementFrame(via.Name, out var viaShown)
                || !GameElementPose(holder, previous, alpha, gameElement, out var at, out var turn)
                || !GameElementPose(holder, previous, alpha, via.Element, out var viaAt, out var viaTurn)) return false;
            var rel = Matrix4x4.TRS(viaAt, viaTurn, Vector3.one).inverse * Matrix4x4.TRS(at, turn, Vector3.one);
            frame = viaShown * rel;
            return true;
        }

        /// <summary>The shown frame of the element the game map's <paramref name="name"/> sits on: the shown socket (or
        /// bone) of that name, less the game socket's offset (both in the node's own space; equal under identity).</summary>
        private bool NamedElementFrame(string name, out Matrix4x4 frame)
        {
            frame = Matrix4x4.identity;
            Vector3 gameOffset = Game.TrySocket(name, out var gs) ? RigMap.NodeOffset(gs.Offset) : Vector3.zero;
            if (Shown.TrySocket(name, out var s) && _nodes.TryGetValue(s.Element, out var node) && IsPosed(node))
            {
                frame = Matrix4x4.TRS(node.TransformPoint(RigMap.NodeOffset(s.Offset) - gameOffset), node.rotation, Vector3.one);
                return true;
            }
            if (Bone(name) is { } bone && IsPosed(bone))
            {
                frame = Matrix4x4.TRS(bone.TransformPoint(-gameOffset), bone.rotation, Vector3.one);
                return true;
            }
            return false;
        }

        private (string Name, int Element) PickVia(Actor holder, Actor? previous, float alpha, int gameElement)
        {
            // the skeleton's own answer (the shown skeleton is the game's): the first ancestor the game map names
            if (ReferenceEquals(Game, Shown) && _nodes.TryGetValue(gameElement, out var t))
                for (t = t.parent; t != null; t = t.parent)
                {
                    if (!StateView3D.BoneDriver.TryParseSkeletonElement(t.name, out int e)) continue;
                    string n = RigSeam.NameOn(Game, e);
                    if (n.Length > 0 && Posed(n)) return (n, e);
                }
            // a replacement without the game's skeleton: the nearest named element in the game's pose
            if (!GameElementPose(holder, previous, alpha, gameElement, out var at, out _)) return ("", -1);
            (string, int) best = ("", -1); float least = float.MaxValue;
            foreach (var s in Game.Sockets) Consider(s.Name, s.Element);
            foreach (var b in Game.Bones) Consider(b.Name, b.Element);
            return best;

            void Consider(string n, int e)
            {
                if (e == gameElement || !Posed(n) || !GameElementPose(holder, previous, alpha, e, out var p, out _)) return;
                float d = (p - at).sqrMagnitude;
                if (d < least) { least = d; best = (n, e); }
            }
        }

        /// <summary>Whether the shown node <paramref name="name"/> names (a socket's element, else a bone) is one the bone
        /// driver poses each frame.</summary>
        private bool Posed(string name)
        {
            Transform? node = Shown.TrySocket(name, out var s) ? Node(s.Element) : Bone(name);
            return node != null && IsPosed(node);
        }

        private bool IsPosed(Transform node) =>
            _classic.Bones != null && _classic.Bones.TryMappedElement(node, out int e) && e >= 0;

        private bool ShownFrame(string name, out Matrix4x4 frame)
        {
            frame = Matrix4x4.identity;
            if (!SocketFrame(name, out var p, out var r)) return false;
            frame = Matrix4x4.TRS(p, r, Vector3.one);
            return true;
        }

        public int SkinnedRenderers(List<SkinnedMeshRenderer> into) => _classic.SkinnedRenderers(into);
        public bool[]? SkinnedElements(int count) => _classic.SkinnedElements(count);
        public bool Skeleton(List<Transform> bones, List<int> parents, List<int> elements, List<Matrix4x4> rests) =>
            _classic.Skeleton(bones, parents, elements, rests);
        public bool GamePose(Vector3[] position, Quaternion[] rotation, Vector3[] scale) =>
            _classic.GamePose(position, rotation, scale);
        public Transform? PosedPart(Actor a) => _classic.PosedPart(a);
        public bool GameElementPose(Actor a, Actor? previous, float alpha, int element, out Vector3 position, out Quaternion rotation) =>
            StateView3D.GameBonePose(a, previous, alpha, element, out position, out rotation);
        public int BoneIndexForElement(int element, IReadOnlyList<int> bodyElements) =>
            _classic.BoneIndexForElement(element, bodyElements);
        public bool RagdollGameGrip(Actor holder, Actor? previous, float alpha, int parentBone, int handElement,
            Transform handBone, Vector3 gameWeaponPos, Quaternion gameWeaponRot, out Vector3 gripAt, out Quaternion gripTurn) =>
            _classic.RagdollGameGrip(holder, previous, alpha, parentBone, handElement, handBone, gameWeaponPos, gameWeaponRot, out gripAt, out gripTurn);
        public bool WeaponReturnTarget(Actor holder, Actor? previous, float alpha, int parentBone,
            Vector3 gameWeaponPos, Quaternion gameWeaponRot, out Vector3 targetPos, out Quaternion targetRot) =>
            _classic.WeaponReturnTarget(holder, previous, alpha, parentBone, gameWeaponPos, gameWeaponRot, out targetPos, out targetRot);
    }

    /// <summary>
    /// Retargeting by global rotations (the B156 follow-up for lane 4): a shown bone takes the game bone's global turn
    /// away from its own rest, so static helpers the game keeps at one place (Chest and Neck co-located on the party)
    /// cost nothing, and differing local frames between the two skeletons never compound down a chain.
    /// </summary>
    internal static class RigRetarget
    {
        /// <summary>
        /// The shown bone's global rotation (model space): the game bone's global <paramref name="gameGlobal"/> times the
        /// turn from the game bone's rest to the shown bone's rest. Rests are the maps' game-space rest rotations.
        /// </summary>
        public static Quaternion GlobalRotation(Quaternion gameGlobal, Quaternion gameRest, Quaternion shownRest) =>
            gameGlobal * (Quaternion.Inverse(RigMap.UnityRotation(gameRest)) * RigMap.UnityRotation(shownRest));

        /// <summary>A local rotation under <paramref name="parentGlobal"/> from a global one.</summary>
        public static Quaternion Local(Quaternion parentGlobal, Quaternion global) => Quaternion.Inverse(parentGlobal) * global;

        /// <summary>The shown hips' place: the game hips' place scaled by the legs' ratio (feet stay planted; spec §8).</summary>
        public static Vector3 HipsPosition(Vector3 gameHips, RigMap game, RigMap shown) =>
            game.HipsHeight > 1e-4f && shown.HipsHeight > 1e-4f ? gameHips * (shown.HipsHeight / game.HipsHeight) : gameHips;
    }
}
