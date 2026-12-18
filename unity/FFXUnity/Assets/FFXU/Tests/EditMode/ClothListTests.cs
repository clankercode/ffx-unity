// FFXU (lane B242, cloth-list): the cloth list is built once and kept over plain game updates; only a change builds it again.
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;
using Retarget = FFXU.Runtime.Looks.ModelDetail.ClothRetargetMap;

namespace FFXU.Tests.EditMode
{
    public sealed class ClothListTests
    {
        private const ushort Tidus = 17, Auron = 4, Wakka = 5, Low = 1, High = 2, Piece = 12, Instance = 3;
        private const int Points = 4;

        [TearDown]
        public void TearDown()
        {
            ClothView.FetchForTest = null;
            GameStateView.OwnCameraForTest = null;
            ClothView.MeasureFallback = GameSettings.Flag("selftest-hd-sleeves");
            ClothView.RebuildEveryUpdate = GameSettings.Arg("cloth-list") == "rebuild";
            ClothFallback.Forced.Clear();
            ClothFallback.Enabled = !GameSettings.Flag("no-cloth-fallback");
            ClothFallback.ClearCaches();
        }

        /// <summary>The world as the list asks it: which model each slot shows, which are swapped, and the room.</summary>
        private sealed class World : ClothView.IActorWorld
        {
            public readonly Dictionary<ushort, ClassicLibrary.Instance> Models = new();
            public readonly HashSet<ushort> Swapped = new();
            public string Level = "guad06";
            public string MapLevel => Level;
            public ClassicLibrary.Instance ActorModel(ushort slot) => Models.TryGetValue(slot, out var m) ? m : null;
            public bool IsReplaced(ushort slot) => false;
            public bool OwnsRoot(ushort slot) => false;
            public bool IsModelSwapped(ushort slot) => Swapped.Contains(slot);
            public string VisualModelName(ushort slot) => null;
        }

        /// <summary>A segment of the game's cloth frame: its points lie at (<see cref="X"/> + i, 2, 3) in Unity space, weight 1.</summary>
        private struct Seg
        {
            public ushort Slot, Piece;
            public float X;
            public int Count;
        }

        private static Seg At(ushort slot, float x, int count = Points, ushort piece = Piece) =>
            new Seg { Slot = slot, Piece = piece, X = x, Count = count };

        /// <summary>The game's cloth frames by update; <see cref="Read"/> counts the ones the list asked for.</summary>
        private sealed class Frames
        {
            private readonly Dictionary<uint, ClothView.Frame> _of = new();
            public int Read;

            public void Add(uint update, params Seg[] segments) => _of[update] = ClothFrame(update, segments);
            public ClothView.Frame Of(uint update)
            {
                Read++;
                return _of.TryGetValue(update, out var f) ? f : null;
            }
        }

        private static void U16(byte[] b, int at, int v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
        private static void U32(byte[] b, int at, uint v) { U16(b, at, (ushort)v); U16(b, at + 2, (ushort)(v >> 16)); }
        private static void F32(byte[] b, int at, float v) => Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, at, 4);

        /// <summary>
        /// The game's cloth frame of one update as the native side writes it (a 16-byte head, then per actor an 8-byte head
        /// and its segments of an 80-byte head and 32 bytes a point). Every segment gets its own actor block.
        /// </summary>
        private static ClothView.Frame ClothFrame(uint update, params Seg[] segments)
        {
            int length = 16;
            foreach (var s in segments) length += 8 + 80 + 32 * s.Count;
            var b = new byte[length];
            U32(b, 0, 0x48544c43); U16(b, 4, 1); U32(b, 8, update); U32(b, 12, (uint)segments.Length);
            int at = 16;
            foreach (var s in segments)
            {
                U16(b, at, s.Slot); U16(b, at + 6, 1);
                at += 8;
                U16(b, at, Instance); U16(b, at + 4, Low); U16(b, at + 6, s.Piece);
                U32(b, at + 8, (uint)s.Count); U32(b, at + 12, (uint)s.Count);
                int pos = at + 80 + 16 * s.Count, w = at + 80 + 28 * s.Count;
                for (int i = 0; i < s.Count; i++)
                {
                    // the game's space mirrors Unity's x
                    F32(b, pos + 12 * i, -(s.X + i)); F32(b, pos + 12 * i + 4, 2f); F32(b, pos + 12 * i + 8, 3f);
                    F32(b, w + 4 * i, 1f);
                }
                at += 80 + 32 * s.Count;
            }
            var frame = new ClothView.Frame { Bytes = b };
            Assert.That(frame.Index(b.Length), Is.True, "the frame reads back");
            return frame;
        }

        private static Actor Character(ushort slot, string model, bool drawn = true) => new Actor
        {
            Slot = slot, Id = (ushort)(0x2000 + slot), Kind = 2, Model = model, Drawn = drawn, Alpha = 1,
            World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 140, 1 },
        };

        private static Snapshot Snap(uint update, params Actor[] actors)
        {
            var s = new Snapshot { Update = update };
            foreach (var a in actors) s.Actors.Add(a);
            return s;
        }

        /// <summary>
        /// A character's cloth model and the view the list reads: two classic surfaces of <see cref="Points"/> points on one
        /// renderer, or (swapped) one high-detail surface of 2 points through a transfer from the low-poly segment. With
        /// <paramref name="drivable"/> the renderer shows a mesh the C# cloth can drive (<see cref="Drivable"/>); with a
        /// <paramref name="group"/> (swapped) a hair part the low-poly cloth moves by displacement (lane B158).
        /// </summary>
        private sealed class Rig : IDisposable
        {
            public readonly ClothView Cloth = new();
            public readonly GameStateView View = new();
            public readonly World World = new();
            public readonly List<ClothView.Binding> Surfaces = new();
            private readonly List<GameObject> _made = new();
            private Mesh _mesh;
            private int _frame = 100;
            private readonly string _lowModel;

            public Rig(ushort slot, string model, bool swapped = false, Retarget.DisplacementGroup group = null, bool drivable = false,
                string lowModel = null)
            {
                _lowModel = lowModel;
                ClassicLibrary.Instance instance = Model(model, swapped, group, drivable);
                World.Models[slot] = instance;
                if (swapped) World.Swapped.Add(slot);
            }

            private ClassicLibrary.Instance Model(string name, bool swapped, Retarget.DisplacementGroup group, bool drivable)
            {
                var root = new GameObject("model " + name); _made.Add(root);
                var node = new GameObject("sleeve"); _made.Add(node); node.transform.SetParent(root.transform, false);
                var renderer = node.AddComponent<MeshRenderer>();
                if (drivable) { _mesh = Drivable(); node.AddComponent<MeshFilter>().sharedMesh = _mesh; }
                ClassicLibrary.Instance instance;
                if (swapped)
                {
                    // a drivable swapped surface spans the drivable mesh's 4 slots (2 of them free), as a C# cloth needs
                    int count = drivable ? Points : 2;
                    var high = new ClothView.Surface(High, 1, 0, count, 2);
                    var low = new ClothView.Surface(Low, Piece, 0, Points, 2);
                    var map = new Retarget(_lowModel ?? name, "c101");
                    var binds = new Retarget.TriBind[count];
                    binds[0] = new Retarget.TriBind(0, 1, 2, 1f, 0f, 0f, 0f);   // the low segment's point 0
                    for (int i = 1; i < count; i++) binds[i] = new Retarget.TriBind(i, 0, 0, 1f, 0f, 0f, 0f);   // its point i
                    map.Surfaces[(High, 1, count)] = new Retarget.SurfaceTransfer(high, low, binds);
                    instance = new ClassicLibrary.Instance(root, null, false, map);
                    var item = new ClothView.Binding { Renderer = renderer, Instance = Instance, Surface = high };
                    instance.Cloth.Add(item);
                    Surfaces.Add(item);
                }
                else
                {
                    instance = new ClassicLibrary.Instance(root);
                    for (int i = 0; i < 2; i++)
                    {
                        var item = new ClothView.Binding
                        {
                            Renderer = renderer, Instance = Instance, Surface = new ClothView.Surface(Low, (ushort)(Piece + i), 0, Points, 2),
                        };
                        instance.Cloth.Add(item);
                        Surfaces.Add(item);
                    }
                }
                if (group != null)
                {
                    var item = new ClothView.Binding
                    {
                        Renderer = renderer, Instance = Instance, Surface = new ClothView.Surface(0, 0, 0, group.TotalSlots, 2), DisplacementGroup = group,
                    };
                    instance.Cloth.Add(item);
                    Surfaces.Add(item);
                }
                return instance;
            }

            /// <summary>Another model instance for the same character (a pool's swap).</summary>
            public ClassicLibrary.Instance AnotherModel() => Model("another", false, null, false);

            /// <summary>The view shows the game's update <paramref name="current"/> (after <paramref name="previous"/>) in a new frame.</summary>
            public void Show(Snapshot previous, Snapshot current, bool cut = false)
            {
                View.FrameOverride = ++_frame;
                View.SetStateForTest(previous, current, 1f, current.Update, cut);
            }

            public bool Tick(bool rebuild = false) => Cloth.TickListForTest(View, World, rebuild);
            public Vector4 Texel(int slot, int cur) => Cloth.TexelForTest(slot, cur);

            public void Dispose()
            {
                Cloth.Dispose();
                foreach (var go in _made) if (go != null) UnityEngine.Object.DestroyImmediate(go);
                if (_mesh != null) UnityEngine.Object.DestroyImmediate(_mesh);
            }
        }

        /// <summary>
        /// A mesh the C# cloth drives (as ClothFallbackTests'): 4 slots, the first two pinned, whose UV 2 is their atlas slot.
        /// </summary>
        private static Mesh Drivable()
        {
            var mesh = new Mesh { name = "sleeve cloth" };
            mesh.SetVertices(new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 1) });
            mesh.SetUVs(2, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(2, 0), new Vector2(3, 0) });
            mesh.SetColors(new[] { new Color(0.2f, 0, 0, 1), new Color(0.2f, 0, 0, 1), Color.white, Color.white });
            mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            return mesh;
        }

        /// <summary>A character the game hid for its camera alone (outside its frustum, may be culled: the hide byte's frustum bit, the cull's flag, a bone): it does not draw it.</summary>
        private static Actor Culled(ushort slot, string model)
        {
            var a = WithBone(slot, model);
            a.Drawn = false; a.Hidden = GameStateView.FrustumHideBit; a.Flags = GameStateView.CullApplies;
            return a;
        }

        /// <summary>A character posed at the origin's bone 0 (an identity matrix): the bone a hair group hangs from.</summary>
        private static Actor WithBone(ushort slot, string model)
        {
            var a = Character(slot, model);
            a.Bones.Add(new Bone { Matrix = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 } });
            return a;
        }

        /// <summary>
        /// A swapped model's hair part, moved as one cluster by the low-poly cloth segment (<see cref="Low"/>, <see cref="Piece"/>)
        /// round bone 0 of <paramref name="a"/>. Its bind pose is where update 1's points are (at x 10), in the bone's space.
        /// </summary>
        private static Retarget.DisplacementGroup Hair(Actor a)
        {
            Matrix4x4 bone = StateView3D.GameBone(a, 0).inverse;
            var rest = new Vector3[Points];
            var weights = new float[Points];
            for (int i = 0; i < Points; i++) { rest[i] = bone.MultiplyPoint3x4(Point(10 + i)); weights[i] = 1f; }
            var segment = new Retarget.DisplacementSegment(new ClothView.Surface(Low, Piece, 0, Points, 2), 0, 0, rest, rest, weights, 0f, 1f, Vector3.zero, Vector3.one);
            var cluster = new Retarget.DisplacementCluster(0, new[] { 0 }, Vector3.zero, Vector3.one, false, 0f, -1f, Vector3.up, 1f, 0.5f);
            return new Retarget.DisplacementGroup(0, 0, new[] { segment }, new[] { cluster });
        }

        private static Vector4 Point(int x) => new Vector4(x, 2f, 3f, 1f);
        private static void Use(Frames frames) => ClothView.FetchForTest = (update, keep) => frames.Of(update);
        private static (int Builds, int Kept, int Blocks) Counts =>
            (ClothView.ListRebuilds, ClothView.ListRefreshes, ClothView.BlockWrites);

        private static void Built(int since, int count, string because) =>
            Assert.That(ClothView.ListRebuilds - since, Is.EqualTo(count), because);
        private static void Kept(int since, int count, string because) =>
            Assert.That(ClothView.ListRefreshes - since, Is.EqualTo(count), because);

        [Test]
        public void APlainUpdateKeepsTheListAndMovesTheTexels()
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1));
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1));
            Use(frames);
            using var rig = new Rig(Tidus, "c001");
            var one = Snap(1, Character(Tidus, "c001"));
            rig.Show(null, one);
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, 1, "the first update builds the list");
            Assert.That(ClothView.BlockWrites - before.Blocks, Is.EqualTo(2), "each surface's property block once");
            int first = rig.Surfaces[0].Base, second = rig.Surfaces[1].Base;
            Assert.That(first, Is.GreaterThanOrEqualTo(0));
            Assert.That(second, Is.EqualTo(first + Points), "the surfaces sit one after the other in the atlas");
            Assert.That(rig.Texel(first + 1, 1), Is.EqualTo(Point(11)), "update 1's second point");

            // a plain new update: the same character, and the game's points moved
            rig.Show(one, Snap(2, Character(Tidus, "c001")));
            before = Counts;
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, 0, "a plain update does not build the list again");
            Kept(before.Kept, 1, "a plain update keeps the list");
            Assert.That(ClothView.BlockWrites - before.Blocks, Is.EqualTo(0), "and writes no property block");
            Assert.That(rig.Surfaces[0].Base, Is.EqualTo(first), "the first binding is kept");
            Assert.That(rig.Surfaces[1].Base, Is.EqualTo(second), "the second binding is kept");
            Assert.That(rig.Texel(first + 1, 1), Is.EqualTo(Point(21)), "this update's point");
            Assert.That(rig.Texel(first + 1, 0), Is.EqualTo(Point(11)), "the update before's point");
            Assert.That(rig.Texel(second + Points - 1, 1), Is.EqualTo(Point(20 + Points - 1)), "the second surface moved too");
        }

        [Test]
        public void AnotherRoomFreesTheClothStatesMemory()
        {
            // lane B243: every surface begins again in a room, so the state the job kept for a surface is given back
            // when the room changes (ClothFallbackJob.ReleaseAll)
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1));
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1));
            frames.Add(3, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1));
            Use(frames);
            using var rig = new Rig(Tidus, "c001");
            var one = Snap(1, Character(Tidus, "c001"));
            var two = Snap(2, Character(Tidus, "c001"));
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True, "the first update builds the list");
            var held = ClothJobStateTests.Held();       // a surface stepped in this room: its state is the job's
            Assert.IsNotNull(held.Mem);
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks);
            rig.Show(one, two, false);
            Assert.That(rig.Tick(), Is.True);
            Assert.IsNotNull(held.Mem, "the same room: the state is kept");
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks);
            rig.World.Level = "guad07";
            rig.Show(two, Snap(3, Character(Tidus, "c001")), false);
            Assert.That(rig.Tick(), Is.True);
            Assert.IsNull(held.Mem, "another room: no surface keeps its state");
            Assert.AreEqual(0, ClothFallbackJob.LiveBlocks);
        }

        [Test]
        public void WithTheRebuildRuleAPlainUpdateBuildsAgain()
        {
            // --cloth-list=rebuild, the rule before lane B242
            ClothView.RebuildEveryUpdate = true;
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1));
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1));
            Use(frames);
            using var rig = new Rig(Tidus, "c001");
            var one = Snap(1, Character(Tidus, "c001"));
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True);
            int first = rig.Surfaces[0].Base;
            rig.Show(one, Snap(2, Character(Tidus, "c001")));
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, 1, "built again");
            Kept(before.Kept, 0, "nothing kept");
            Assert.That(rig.Texel(first + 1, 1), Is.EqualTo(Point(21)), "and the points still move");
        }

        private sealed class Next
        {
            public Snapshot Two;
            public bool Cut;
        }

        /// <summary>
        /// Tidus and Auron get their cloth from the game's updates 1 and 2 (the points moved). A plain second update keeps
        /// the list; one with <paramref name="change"/> (to the game's frame, the view or the world) builds it again.
        /// </summary>
        private static void SecondUpdate(string because, Action<Rig, Frames, Next> change, bool kept = false)
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1), At(Auron, 30f), At(Auron, 30f, piece: Piece + 1));
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1), At(Auron, 40f), At(Auron, 40f, piece: Piece + 1));
            Use(frames);
            using var rig = new Rig(Tidus, "c001");
            using var auron = new Rig(Auron, "c003");
            foreach (var m in auron.World.Models) rig.World.Models[m.Key] = m.Value;
            var one = Snap(1, Character(Tidus, "c001"), Character(Auron, "c003"));
            var next = new Next { Two = Snap(2, Character(Tidus, "c001"), Character(Auron, "c003")) };
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True, "the first update builds the list");
            int tidus = rig.Surfaces[0].Base, auronBase = auron.Surfaces[0].Base;
            change(rig, frames, next);
            rig.Show(one, next.Two, next.Cut);
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, kept ? 0 : 1, because);
            Kept(before.Kept, kept ? 1 : 0, because);
            if (kept)
            {
                Assert.That(rig.Surfaces[0].Base, Is.EqualTo(tidus), "the bindings are kept");
                Assert.That(auron.Surfaces[0].Base, Is.EqualTo(auronBase), "the bindings are kept");
                Assert.That(rig.Texel(tidus, 1), Is.EqualTo(Point(20)), "and the points move");
                Assert.That(rig.Texel(auronBase + Points - 1, 1), Is.EqualTo(Point(40 + Points - 1)));
            }
        }

        [Test]
        public void APlainUpdateKeepsTwoCharactersLists() =>
            SecondUpdate("nothing changed", (rig, frames, next) => { }, kept: true);

        [Test]
        public void AnActorComingBuildsAgain() => SecondUpdate("a character came", (rig, frames, next) =>
            next.Two = Snap(2, Character(Tidus, "c001"), Character(Auron, "c003"), Character(Wakka, "c004")));

        [Test]
        public void AnActorGoingBuildsAgain() =>
            SecondUpdate("a character went", (rig, frames, next) => next.Two = Snap(2, Character(Tidus, "c001")));

        [Test]
        public void AnotherModelInstanceBuildsAgain() =>
            SecondUpdate("the character's model was swapped for another instance", (rig, frames, next) =>
                rig.World.Models[Auron] = rig.AnotherModel());

        [Test]
        public void TheGameNotDrawingACharacterBuildsAgain() => SecondUpdate("the game stopped drawing a character", (rig, frames, next) =>
            next.Two = Snap(2, Character(Tidus, "c001"), Character(Auron, "c003", drawn: false)));

        [Test]
        public void ASegmentGoneBuildsAgain() => SecondUpdate("the game's frame lost a segment", (rig, frames, next) =>
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1)));

        [Test]
        public void ASegmentOfAnotherSizeBuildsAgain() => SecondUpdate("a segment came in another size", (rig, frames, next) =>
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1), At(Auron, 40f, count: Points + 1), At(Auron, 40f, piece: Piece + 1)));

        [Test]
        public void ACutBuildsAgain() => SecondUpdate("a cut", (rig, frames, next) => next.Cut = true);

        [Test]
        public void AnotherRoomBuildsAgain() => SecondUpdate("the room changed", (rig, frames, next) => rig.World.Level = "guad07");

        [Test]
        public void TheForcedListChangedBuildsAgain() =>
            SecondUpdate("a character was forced onto the C# cloth", (rig, frames, next) => ClothFallback.Forced.Add("c003"));

        [Test]
        public void TheCClothSwitchedBuildsAgain() =>
            SecondUpdate("the C# cloth was switched off", (rig, frames, next) => ClothFallback.Enabled = false);

        [Test]
        public void TheGameTakingASkinnedSurfaceOverBuildsAgain()
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f));                                      // the game simulates the first surface only
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1));    // now the second too
            Use(frames);
            using var rig = new Rig(Tidus, "c001");
            var one = Snap(1, Character(Tidus, "c001"));
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True);
            Assert.That(rig.Surfaces[1].Base, Is.EqualTo(int.MinValue), "the second surface draws skinned");
            rig.Show(one, Snap(2, Character(Tidus, "c001")));
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, 1, "the game's cloth took the surface over");
            Kept(before.Kept, 0, "the game's cloth took the surface over");
            Assert.That(rig.Surfaces[1].Base, Is.EqualTo(Points), "and drives it now");
        }

        [Test]
        public void TheGameSimulatingACClothSurfacesClothBuildsAgain()
        {
            // update 1: the game's camera culled the character, so it simulates none of its cloth; under FFXU's own camera
            // (the character shown) the C# cloth drives its two surfaces
            var frames = new Frames();
            frames.Add(1);
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1));
            Use(frames);
            GameStateView.OwnCameraForTest = true;
            using var rig = new Rig(Tidus, "c001", drivable: true);
            var culled = Culled(Tidus, "c001");
            var one = Snap(1, culled);
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Assert.That(rig.Surfaces[0].Base, Is.GreaterThanOrEqualTo(0), "the C# cloth drives the first surface");
            Assert.That(rig.Surfaces[1].Base, Is.GreaterThanOrEqualTo(0), "and the second");
            // update 2: the game simulates the character's cloth again (the character as it was): the game's cloth takes over,
            // blended from where the C# cloth left the surfaces (B194's hand-off, ClothFallback.HandoffUpdates updates)
            var two = Snap(2, culled);
            rig.Show(one, two);
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Built(before.Builds, 1, "the game's cloth came back for a surface the C# cloth drove: the list is built again");
            Kept(before.Kept, 0, "nothing kept");
            Assert.That(rig.Cloth.FallbackShown.Surfaces, Is.EqualTo(0), "no surface is driven by the C# cloth now");
            Assert.That(rig.Cloth.Shown.Unmatched, Is.EqualTo(0), "the game's two segments are taken");
            // the plain updates after keep the list; the hand-off over, the surfaces show the game's points
            Snapshot prev = two;
            for (uint u = 3; u <= 2 + ClothFallback.HandoffUpdates; u++)
            {
                frames.Add(u, At(Tidus, 20f + u), At(Tidus, 20f + u, piece: Piece + 1));
                rig.Show(prev, prev = Snap(u, culled));
                Assert.That(rig.Tick(), Is.True);
            }
            Built(before.Builds, 1, "the plain updates after keep the list");
            Kept(before.Kept, ClothFallback.HandoffUpdates, "the plain updates after keep the list");
            Assert.That(rig.Texel(rig.Surfaces[0].Base, 1), Is.EqualTo(Point(20 + 2 + ClothFallback.HandoffUpdates)), "and the game's cloth drives it");
        }

        [Test]
        public void ALateFrameBuildsAgainAndSoDoesTheNextUpdate()
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1));
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1));
            frames.Add(4, At(Tidus, 40f), At(Tidus, 40f, piece: Piece + 1));
            Use(frames);
            using var rig = new Rig(Tidus, "c001");
            var one = Snap(1, Character(Tidus, "c001"));
            var two = Snap(2, Character(Tidus, "c001"));
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True);
            int first = rig.Surfaces[0].Base;
            rig.Show(one, two);
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, 0, "update 2 is a plain update");
            rig.Show(two, Snap(3, Character(Tidus, "c001")));
            Assert.That(rig.Tick(), Is.True, "update 3's frame is late");
            Built(before.Builds, 1, "a late frame builds the list again");
            Kept(before.Kept, 1, "a late frame keeps nothing");
            Assert.That(rig.Texel(first, 1), Is.EqualTo(Point(20)), "and draws the last frame the game gave");
            rig.Show(Snap(3, Character(Tidus, "c001")), Snap(4, Character(Tidus, "c001")));
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, 2, "the update after a late frame builds the list again");
            Kept(before.Kept, 1, "the update after a late frame keeps nothing");
            Assert.That(rig.Texel(first, 1), Is.EqualTo(Point(40)), "update 4's point");
        }

        [Test]
        public void TheUpdateBeforeIsReadFromTheGameUnlessItIsTheOneWrittenLast()
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1));
            frames.Add(2, At(Tidus, 15f), At(Tidus, 15f, piece: Piece + 1));
            frames.Add(3, At(Tidus, 30f), At(Tidus, 30f, piece: Piece + 1));
            frames.Add(4, At(Tidus, 50f), At(Tidus, 50f, piece: Piece + 1));
            frames.Add(5, At(Tidus, 70f), At(Tidus, 70f, piece: Piece + 1));
            Use(frames);
            using var rig = new Rig(Tidus, "c001");
            int first;
            var snaps = new[] { Snap(1, Character(Tidus, "c001")), Snap(2, Character(Tidus, "c001")), Snap(3, Character(Tidus, "c001")),
                Snap(4, Character(Tidus, "c001")), Snap(5, Character(Tidus, "c001")) };
            rig.Show(null, snaps[0]);
            Assert.That(rig.Tick(), Is.True);
            first = rig.Surfaces[0].Base;
            // update 2 was never drawn (a frame skipped): its points come from the game's frame
            rig.Show(snaps[1], snaps[2]);
            Assert.That(rig.Tick(), Is.True);
            Assert.That(rig.Texel(first, 1), Is.EqualTo(Point(30)), "update 3's point");
            Assert.That(rig.Texel(first, 0), Is.EqualTo(Point(15)), "update 2's point, read from its frame");
            // update 3 was written last (as the current one): its texel is update 4's update before
            rig.Show(snaps[2], snaps[3]);
            Assert.That(rig.Tick(), Is.True);
            Assert.That(rig.Texel(first, 0), Is.EqualTo(Point(30)), "update 3's point");
            Assert.That(rig.Texel(first, 1), Is.EqualTo(Point(50)), "update 4's point");
            // a cut: nothing is interpolated into the new update
            rig.Show(snaps[3], snaps[4], cut: true);
            Assert.That(rig.Tick(), Is.True);
            Assert.That(rig.Texel(first, 0), Is.EqualTo(Point(70)), "a cut shows the new update alone");
            Assert.That(rig.Texel(first, 1), Is.EqualTo(Point(70)));
        }

        [Test]
        public void AnotherCharactersSwappedSurfaceIsDrivenByTheCSharpCloth()
        {
            // Lane B534: the walking model draws Yuna's HD model (c102) on Tidus's actor (c001). Her sleeves' transfers come from
            // her own low-poly model (c002), whose cloth the game never simulates for Tidus's actor: they stayed skinned (rigid
            // sleeves). The C# cloth drives them, as it drives a part with no transfer, and keeps its place over a plain update.
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f, piece: Piece + 5));   // Tidus's own cloth: another model's segment
            frames.Add(2, At(Tidus, 20f, piece: Piece + 5));
            Use(frames);
            using var rig = new Rig(Tidus, "c001", swapped: true, drivable: true, lowModel: "c002");
            var one = Snap(1, Character(Tidus, "c001"));
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            int place = rig.Surfaces[0].Base;
            Assert.That(place, Is.GreaterThanOrEqualTo(0), "the C# cloth drives the other character's sleeve");
            rig.Show(one, Snap(2, Character(Tidus, "c001")));
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Built(before.Builds, 0, "a plain update keeps it");
            Assert.That(rig.Surfaces[0].Base, Is.EqualTo(place), "in its place");
        }

        [Test]
        public void ACharactersOwnModelAndOutfitsAreNeverForeign()
        {
            // Review B534: only another character's model on an actor is foreign (ClothFallback.Foreign, and the C# cloth for
            // every part). A character's own swap, and an outfit on its own member, keep the lane B194 path: the game's
            // cloth drives the surface where the game simulates that piece, through its transfer.
            foreach (var (model, low) in new[] { ("c001", "c101"), ("c002", "x2_c001"), ("c002", "c043") })
            {
                var frames = new Frames();
                frames.Add(1, At(Tidus, 10f));
                frames.Add(2, At(Tidus, 20f));
                Use(frames);
                using var rig = new Rig(Tidus, model, swapped: true, drivable: true, lowModel: low);
                var one = Snap(1, Character(Tidus, model));
                rig.Show(null, one);
                Assert.That(rig.Tick(), Is.True);
                rig.Cloth.CompleteStep();
                int place = rig.Surfaces[0].Base;
                Assert.That(place, Is.GreaterThanOrEqualTo(0), $"{model} drawn through {low}: the game's cloth drives its own surface");
                Assert.That(rig.Texel(place, 1).x, Is.EqualTo(10f).Within(1e-4f), "through its transfer: the low-poly point 0");
            }
            // the game simulates none of the surface's own piece for the actor: off, as it was before the lane
            var none = new Frames();
            none.Add(1, At(Tidus, 10f, piece: Piece + 5));
            none.Add(2, At(Tidus, 20f, piece: Piece + 5));
            Use(none);
            using var own = new Rig(Tidus, "c001", swapped: true, drivable: true);
            own.Show(null, Snap(1, Character(Tidus, "c001")));
            Assert.That(own.Tick(), Is.True);
            own.Cloth.CompleteStep();
            Assert.That(own.Surfaces[0].Base, Is.EqualTo(int.MinValue), "a character's own model takes no foreign path");
        }

        [Test]
        public void ASwappedSurfaceKeepsItsPlaceOverAPlainUpdate()
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f));
            frames.Add(2, At(Tidus, 20f));
            Use(frames);
            using var rig = new Rig(Tidus, "c001", swapped: true);
            var one = Snap(1, Character(Tidus, "c001"));
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True);
            int place = rig.Surfaces[0].Base;
            Assert.That(place, Is.GreaterThanOrEqualTo(0), "the game's cloth drives the high-detail surface");
            Assert.That(rig.Texel(place, 1).x, Is.EqualTo(10f).Within(1e-4f), "through its transfer: the low-poly point 0");
            Assert.That(rig.Texel(place + 1, 1).x, Is.EqualTo(11f).Within(1e-4f), "the low-poly point 1");
            rig.Show(one, Snap(2, Character(Tidus, "c001")));
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, 0, "a plain update keeps the swapped surface's place");
            Kept(before.Kept, 1, "a plain update keeps the swapped surface's place");
            Assert.That(ClothView.BlockWrites - before.Blocks, Is.EqualTo(0), "and writes no property block");
            Assert.That(rig.Surfaces[0].Base, Is.EqualTo(place));
            Assert.That(rig.Texel(place, 1).x, Is.EqualTo(20f).Within(1e-4f), "the points moved");
            Assert.That(rig.Texel(place + 1, 1).x, Is.EqualTo(21f).Within(1e-4f));
            // the game's frame lost the low-poly segment: the surface draws skinned
            frames.Add(3);
            rig.Show(Snap(2, Character(Tidus, "c001")), Snap(3, Character(Tidus, "c001")));
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, 1, "the low-poly segment gone builds the list again");
            Assert.That(rig.Surfaces[0].Base, Is.EqualTo(int.MinValue), "and the surface draws skinned");
        }

        [Test]
        public void ATransferredSegmentOfAnotherSizeBuildsAgain()
        {
            // the low-poly segment a swapped surface's points come through came in another layout
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f));
            frames.Add(2, At(Tidus, 20f, 3));
            Use(frames);
            using var rig = new Rig(Tidus, "c001", swapped: true);
            rig.Show(null, Snap(1, Character(Tidus, "c001")));
            Assert.That(rig.Tick(), Is.True);
            var before = Counts;
            rig.Show(Snap(1, Character(Tidus, "c001")), Snap(2, Character(Tidus, "c001")));
            Assert.That(rig.Tick(), Is.True);
            Built(before.Builds, 1, "the transferred segment came in another size");
            Kept(before.Kept, 0, "the transferred segment came in another size");
        }

        [Test]
        public void TheUnmatchedScanCountsEachOfTheGamesSegmentsOnce()
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1), At(Tidus, 10f, piece: 99), At(Tidus, 10f, piece: 98),
                At(Auron, 30f), At(Auron, 30f, piece: Piece + 1), At(Auron, 30f, piece: 97));
            Use(frames);
            using var rig = new Rig(Tidus, "c001");
            using var auron = new Rig(Auron, "c003");
            foreach (var m in auron.World.Models) rig.World.Models[m.Key] = m.Value;
            rig.Show(null, Snap(1, Character(Tidus, "c001"), Character(Auron, "c003")));
            Assert.That(rig.Tick(), Is.True);
            Assert.That(rig.Cloth.Shown.Unmatched, Is.EqualTo(3), "three of the game's segments match no surface: counted once each");
            Assert.That(rig.Cloth.Shown.Segments, Is.EqualTo(4), "the four that match were taken");
        }

        [Test]
        public void AKeptUpdateCountsTheGamesUnmatchedSegmentsAgain()
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1));
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1), At(Tidus, 20f, piece: 99));
            Use(frames);
            using var rig = new Rig(Tidus, "c001");
            var one = Snap(1, Character(Tidus, "c001"));
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True);
            Assert.That(rig.Cloth.Shown.Unmatched, Is.EqualTo(0), "update 1: the game's two segments match the two surfaces");
            rig.Show(one, Snap(2, Character(Tidus, "c001")));
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            Kept(before.Kept, 1, "the list is kept");
            Built(before.Builds, 0, "the list is kept");
            Assert.That(rig.Cloth.Shown.Unmatched, Is.EqualTo(1), "a segment the update brought that matches no surface is counted the update it comes");
            Assert.That(rig.Cloth.Shown.Segments, Is.EqualTo(2), "the two that match are taken");
        }

        [Test]
        public void AHairGroupKeepsItsPlaceOverAPlainUpdateAndWritesWhatABuildWrites()
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f));
            frames.Add(2, At(Tidus, 12f));
            Use(frames);
            var actor = WithBone(Tidus, "c001");
            var one = Snap(1, actor);
            var two = Snap(2, actor);
            // the same two updates, the second kept by the rule, then the second built again: what the rule kept must be the same
            Vector4 first, keptCur, keptPrev;
            int place;
            using (var rig = new Rig(Tidus, "c001", swapped: true, group: Hair(actor)))
            {
                rig.Show(null, one);
                Assert.That(rig.Tick(), Is.True);
                place = rig.Surfaces[1].Base;
                Assert.That(place, Is.GreaterThanOrEqualTo(0), "the low-poly cloth moves the hair part");
                Assert.That(rig.Surfaces[1].Mode, Is.EqualTo(1), "in the displacement mode");
                Assert.That(rig.Cloth.Shown.Unmatched, Is.EqualTo(0), "the group's segment is taken, not unmatched");
                first = rig.Texel(place, 1);
                rig.Show(one, two);
                var before = Counts;
                Assert.That(rig.Tick(), Is.True);
                Built(before.Builds, 0, "a plain update keeps the hair group's place");
                Kept(before.Kept, 1, "a plain update keeps the hair group's place");
                Assert.That(ClothView.BlockWrites - before.Blocks, Is.EqualTo(0), "and writes no property block");
                Assert.That(rig.Surfaces[1].Base, Is.EqualTo(place));
                keptCur = rig.Texel(place, 1); keptPrev = rig.Texel(place, 0);
                Assert.That(rig.Cloth.Shown.Unmatched, Is.EqualTo(0), "the kept update counts the group's segment as taken");
            }
            using (var rig = new Rig(Tidus, "c001", swapped: true, group: Hair(actor)))
            {
                rig.Show(null, one);
                Assert.That(rig.Tick(), Is.True);
                rig.Show(one, two);
                Assert.That(rig.Tick(rebuild: true), Is.True);
                Assert.That(rig.Surfaces[1].Base, Is.EqualTo(place), "both lists give the group the same place");
                Assert.That((rig.Texel(place, 1) - keptCur).magnitude, Is.LessThanOrEqualTo(1e-5f), "the kept update's texel is the built one's");
                Assert.That((rig.Texel(place, 0) - keptPrev).magnitude, Is.LessThanOrEqualTo(1e-5f), "and the one before's");
            }
            Assert.That((keptCur - first).magnitude, Is.GreaterThanOrEqualTo(1e-3f), "the game's cloth moved the part between the updates");
        }

        [Test]
        public void AHairGroupStaysOffWhileItsRendererDrawsAMeshWithoutDisplacementUvs()
        {
            // Review B246: a high-detail model draws its plain meshes (no drape, so no UV 2) while its hair variant is
            // prepared; the group must not turn on there (the shader would read a cluster from UVs the mesh has not got)
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f));
            frames.Add(2, At(Tidus, 12f));
            Use(frames);
            var actor = WithBone(Tidus, "c001");
            var one = Snap(1, actor);
            var two = Snap(2, actor);
            var plain = new Mesh { name = "plain" };
            var draped = new Mesh { name = "draped" };
            plain.SetVertices(new[] { Vector3.zero, Vector3.right, Vector3.forward });
            draped.SetVertices(new[] { Vector3.zero, Vector3.right, Vector3.forward });
            draped.SetUVs(2, new[] { Vector2.zero, Vector2.zero, Vector2.zero });
            try
            {
                using var rig = new Rig(Tidus, "c001", swapped: true, group: Hair(actor));
                var filter = rig.Surfaces[1].Renderer.gameObject.AddComponent<MeshFilter>();
                filter.sharedMesh = plain;
                rig.Show(null, one);
                Assert.That(rig.Tick(), Is.True);
                Assert.That(rig.Surfaces[1].Base, Is.EqualTo(int.MinValue), "the plain mesh has no UV 2: the hair part stays skinned");
                // the draped mesh comes (a later swap: the effects runtime asks for a build), and the group turns on
                filter.sharedMesh = draped;
                rig.Show(one, two);
                Assert.That(rig.Tick(rebuild: true), Is.True);
                Assert.That(rig.Surfaces[1].Base, Is.GreaterThanOrEqualTo(0), "the draped mesh has UV 2: the low-poly cloth moves the part");
                Assert.That(rig.Surfaces[1].Mode, Is.EqualTo(1), "in the displacement mode");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(plain);
                UnityEngine.Object.DestroyImmediate(draped);
            }
        }

        [Test]
        public void ASwappedSurfaceStaysOffWhileItsRendererDrawsAMeshWithoutItsUvs()
        {
            // Review B246: the same for a swapped cloth surface (r9 F7: c005/c006 sleeves on the plain mesh)
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f));
            frames.Add(2, At(Tidus, 20f));
            Use(frames);
            var plain = new Mesh { name = "plain" };
            var draped = new Mesh { name = "draped" };
            plain.SetVertices(new[] { Vector3.zero, Vector3.right, Vector3.forward });
            draped.SetVertices(new[] { Vector3.zero, Vector3.right, Vector3.forward });
            draped.SetUVs(2, new[] { Vector2.zero, Vector2.zero, Vector2.zero });
            try
            {
                using var rig = new Rig(Tidus, "c001", swapped: true);
                var filter = rig.Surfaces[0].Renderer.gameObject.AddComponent<MeshFilter>();
                filter.sharedMesh = plain;
                var one = Snap(1, Character(Tidus, "c001"));
                rig.Show(null, one);
                Assert.That(rig.Tick(), Is.True);
                Assert.That(rig.Surfaces[0].Base, Is.EqualTo(int.MinValue), "the plain mesh has no UV 2: the surface stays skinned");
                filter.sharedMesh = draped;
                rig.Show(one, Snap(2, Character(Tidus, "c001")));
                Assert.That(rig.Tick(rebuild: true), Is.True);
                Assert.That(rig.Surfaces[0].Base, Is.GreaterThanOrEqualTo(0), "the draped mesh has UV 2: the game's cloth drives it");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(plain);
                UnityEngine.Object.DestroyImmediate(draped);
            }
        }

        [Test]
        public void AClassicSurfaceStaysOffWhileItsRendererDrawsAMeshWithoutItsUvs()
        {
            // Review B246: after F7 a low-poly actor waiting for its Remastered variant still draws its Classic mesh (no
            // UV 2); its surface stays skinned, its segment is not unmatched, and the swap to the draped mesh turns it on
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1));
            frames.Add(2, At(Tidus, 20f), At(Tidus, 20f, piece: Piece + 1));
            Use(frames);
            var plain = new Mesh { name = "plain" };
            var draped = new Mesh { name = "draped" };
            plain.SetVertices(new[] { Vector3.zero, Vector3.right, Vector3.forward });
            draped.SetVertices(new[] { Vector3.zero, Vector3.right, Vector3.forward });
            draped.SetUVs(2, new[] { Vector2.zero, Vector2.zero, Vector2.zero });
            try
            {
                using var rig = new Rig(Tidus, "c001");
                var filter = rig.Surfaces[0].Renderer.gameObject.AddComponent<MeshFilter>();
                filter.sharedMesh = plain;
                var one = Snap(1, Character(Tidus, "c001"));
                rig.Show(null, one);
                Assert.That(rig.Tick(), Is.True);
                Assert.That(rig.Surfaces[0].Base, Is.EqualTo(int.MinValue), "the plain mesh has no UV 2: the surface stays skinned");
                Assert.That(rig.Surfaces[1].Base, Is.EqualTo(int.MinValue), "and so does the second");
                Assert.That(rig.Cloth.Shown.Unmatched, Is.EqualTo(0), "the segments the skinned surfaces would take are not unmatched");
                filter.sharedMesh = draped;
                rig.Show(one, Snap(2, Character(Tidus, "c001")));
                Assert.That(rig.Tick(rebuild: true), Is.True);
                Assert.That(rig.Surfaces[0].Base, Is.GreaterThanOrEqualTo(0), "the draped mesh has UV 2: the game's cloth drives it");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(plain);
                UnityEngine.Object.DestroyImmediate(draped);
            }
        }

        [Test]
        public void ASwapToAMeshWithoutTheUvsDropsTheSurfaceBaseAtOnce()
        {
            // Review B246: a paused game builds no list after F7, so the swap itself must turn off a base its new mesh can't read
            var plain = new Mesh { name = "plain" };
            var draped = new Mesh { name = "draped" };
            plain.SetVertices(new[] { Vector3.zero, Vector3.right, Vector3.forward });
            draped.SetVertices(new[] { Vector3.zero, Vector3.right, Vector3.forward });
            draped.SetUVs(2, new[] { Vector2.zero, Vector2.zero, Vector2.zero });
            try
            {
                using var rig = new Rig(Tidus, "c001");
                var model = rig.World.Models[Tidus];
                var item = rig.Surfaces[0];
                var filter = item.Renderer.gameObject.AddComponent<MeshFilter>();
                filter.sharedMesh = draped;
                var block = new MaterialPropertyBlock();
                item.Base = 7;
                item.Mode = 1;
                block.SetVector("_ClothBase", new Vector4(7f, 1f, 1f, 0f));
                item.Renderer.SetPropertyBlock(block, item.Submesh);
                ClothView.DropBasesWithoutUvs(model);
                Assert.That(item.Base, Is.EqualTo(7), "the draped mesh has UV 2: its base stays");
                filter.sharedMesh = plain;
                ClothView.DropBasesWithoutUvs(model);
                item.Renderer.GetPropertyBlock(block, item.Submesh);
                Assert.That(item.Base, Is.EqualTo(int.MinValue), "the plain mesh has no UV 2: the base is dropped");
                Assert.That(block.GetVector("_ClothBase"), Is.EqualTo(Vector4.zero), "and the renderer no longer reads it");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(plain);
                UnityEngine.Object.DestroyImmediate(draped);
            }
        }

        [Test]
        public void AMeshSwapMovesTheClothRevision()
        {
            // Review B246: the swap that brings the draped mesh in, frames after the sync, must reach the cloth list
            var go = new GameObject("swap");
            var a = new Mesh { name = "a" };
            var b = new Mesh { name = "b" };
            try
            {
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = a;
                int before = ClassicLibrary.MeshSwaps;
                Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, a), Is.True);
                Assert.That(ClassicLibrary.MeshSwaps, Is.EqualTo(before), "the mesh it draws already: no change");
                Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, b), Is.True);
                Assert.That(ClassicLibrary.MeshSwaps, Is.EqualTo(before + 1), "another mesh: the cloth revision moves");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(a);
                UnityEngine.Object.DestroyImmediate(b);
            }
        }

        [Test]
        public void ACameraSwitchBuildsTheListAgainWithoutANewUpdate()
        {
            // the game's frames have no cloth for the character (its camera culled it, so it simulates none)
            var frames = new Frames();
            frames.Add(1);
            frames.Add(2);
            Use(frames);
            using var rig = new Rig(Tidus, "c001", drivable: true);
            var culled = Culled(Tidus, "c001");
            var one = Snap(1, culled);
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Assert.That(rig.Surfaces[0].Base, Is.EqualTo(int.MinValue), "under the game's camera the character is not shown: its cloth is off");

            // FFXU's own camera takes over while the game is held (Free): no new update
            GameStateView.OwnCameraForTest = true;
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Built(before.Builds, 1, "the camera switched: the list is built again on the frame without an update");
            Kept(before.Kept, 0, "nothing kept");
            Assert.That(rig.Surfaces[0].Base, Is.GreaterThanOrEqualTo(0), "and the C# cloth drives the surface");
            Assert.That(rig.Surfaces[0].Fallback, Is.Not.Null, "the surface has a C# cloth");
            // a held frame with the camera as it was keeps the list and only steps the cloth
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Built(before.Builds, 1, "the camera as it was builds nothing");
            // the next game update under the own camera is a plain update
            rig.Show(one, Snap(2, culled));
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Kept(before.Kept, 1, "a plain update under the own camera keeps the list");

            // back to the game's camera, the game still held: the character is not shown again, its cloth is off
            GameStateView.OwnCameraForTest = false;
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Built(before.Builds, 2, "the camera switched back: built again without an update");
            Assert.That(rig.Surfaces[0].Base, Is.EqualTo(int.MinValue), "and the surface's cloth is off again");
            // what else asks between updates (F7's look, a model swapped, the C# cloth switched) builds again too
            Assert.That(rig.Tick(rebuild: true), Is.True);
            Built(before.Builds, 3, "the effects runtime's ask builds the list on a held frame");
        }

        [Test]
        public void AKeptUpdateMeasuresAForcedSurfaceAgainstThisUpdatesSegment()
        {
            var frames = new Frames();
            frames.Add(1, At(Tidus, 10f), At(Tidus, 10f, piece: Piece + 1));
            frames.Add(2, At(Tidus, 12f), At(Tidus, 12f, piece: Piece + 1));
            Use(frames);
            ClothFallback.Forced.Add("c001");
            ClothView.MeasureFallback = true;
            using var rig = new Rig(Tidus, "c001", drivable: true);
            var one = Snap(1, Character(Tidus, "c001"));
            rig.Show(null, one);
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Assert.That(rig.Surfaces[0].Base, Is.GreaterThanOrEqualTo(0), "the forced surfaces are driven by the C# cloth");
            Assert.That(rig.Surfaces[1].Base, Is.GreaterThanOrEqualTo(0), "both of them");
            Assert.That(rig.Cloth.Shown.Unmatched, Is.EqualTo(0), "the game's segments of forced surfaces are taken, not unmatched");
            rig.Show(one, Snap(2, Character(Tidus, "c001")));
            var before = Counts;
            Assert.That(rig.Tick(), Is.True);
            rig.Cloth.CompleteStep();
            Built(before.Builds, 0, "a plain update keeps the forced surfaces' list");
            Kept(before.Kept, 1, "a plain update keeps the forced surfaces' list");
            Assert.That(rig.Cloth.Shown.Unmatched, Is.EqualTo(0), "the kept update counts them as taken");
            for (int k = 0; k < 2; k++)
            {
                var r = rig.Cloth.ReferenceForTest(k);
                Assert.That(r.Cur, Is.Not.Null, $"surface {k} is measured");
                Assert.That(r.Cur.Update, Is.EqualTo(2u), $"surface {k} is measured against this update's frame");
                Assert.That(r.Ci, Is.EqualTo(k), "at its own segment");
                Assert.That(r.Prev == null || r.Prev.Update == 1u && r.Pi == k, Is.True, "and the update before's, when the character is interpolated");
            }
        }
    }
}
