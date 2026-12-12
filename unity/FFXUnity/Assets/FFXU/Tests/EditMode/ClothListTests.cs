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
        /// renderer, or (swapped) one high-detail surface of 2 points through a transfer from the low-poly segment.
        /// </summary>
        private sealed class Rig : IDisposable
        {
            public readonly ClothView Cloth = new();
            public readonly GameStateView View = new();
            public readonly World World = new();
            public readonly List<ClothView.Binding> Surfaces = new();
            private readonly List<GameObject> _made = new();
            private int _frame = 100;

            public Rig(ushort slot, string model, bool swapped = false)
            {
                ClassicLibrary.Instance instance = Model(model, swapped);
                World.Models[slot] = instance;
                if (swapped) World.Swapped.Add(slot);
            }

            private ClassicLibrary.Instance Model(string name, bool swapped)
            {
                var root = new GameObject("model " + name); _made.Add(root);
                var node = new GameObject("sleeve"); _made.Add(node); node.transform.SetParent(root.transform, false);
                var renderer = node.AddComponent<MeshRenderer>();
                ClassicLibrary.Instance instance;
                if (swapped)
                {
                    var high = new ClothView.Surface(High, 1, 0, 2, 2);
                    var low = new ClothView.Surface(Low, Piece, 0, Points, 2);
                    var map = new Retarget(name, "c101");
                    map.Surfaces[(High, 1, 2)] = new Retarget.SurfaceTransfer(high, low, new[]
                    {
                        new Retarget.TriBind(0, 1, 2, 1f, 0f, 0f, 0f),   // the low segment's point 0
                        new Retarget.TriBind(1, 0, 0, 1f, 0f, 0f, 0f),   // its point 1
                    });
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
                return instance;
            }

            /// <summary>Another model instance for the same character (a pool's swap).</summary>
            public ClassicLibrary.Instance AnotherModel() => Model("another", false);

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
            }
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
    }
}
