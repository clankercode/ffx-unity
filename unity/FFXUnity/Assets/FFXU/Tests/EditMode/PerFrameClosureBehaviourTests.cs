#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Allocation;
using FFXU.Runtime;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.Saves;
using FFXU.Runtime.Setup;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using MessageView = FFXU.Runtime.UI.MessageView;

namespace FFXU.Tests.EditMode
{
    // Lane B378 (tick-closures), its review: the lambdas of nine per-frame methods moved into methods and classes
    // of their own. PerFrameClosureTests holds each call to 0 B; these hold what the moved code does. Where the
    // code that was replaced can stand beside it, it is kept here word for word and both run on the same inputs.

    /// <summary>
    /// <c>MessageView.Separate</c> sorted by a comparison lambda; it now puts the order in place box by box. Boxes of
    /// one top overlap when they sit side by side, so which of two tied boxes goes first decides which one moves: the
    /// order is by top, and boxes of one top keep the order they came in (the sort before the lane was not stable).
    /// </summary>
    public sealed class MessageViewSeparateOrderTests
    {
        private const float Gap = 2f, Height = 30f; // Separate's own gap; every box here is as tall

        private static void AssertTops(float[] now, float[] was, string because)
        {
            Assert.That(now.Length, Is.EqualTo(was.Length), because);
            for (int i = 0; i < was.Length; i++)
                Assert.That(now[i], Is.EqualTo(was[i]).Within(1e-4f), because + " (box " + i + ")");
        }

        [Test]
        public void OfTwoBoxesOfOneTopTheFirstStaysAndTheSecondMovesBelow()
        {
            // two side by side on one top (the second moves); a third on that top, far right (not across: stays);
            // a fourth above the first, clear of its gap
            Rect[] boxes =
            {
                new Rect(100, 100, 120, Height), new Rect(140, 100, 120, Height),
                new Rect(600, 100, 120, Height), new Rect(100, 40, 120, Height),
            };
            AssertTops(MessageView.Separate(boxes, 720f), new[] { 100f, 100f + Height + Gap, 100f, 40f },
                "the tie is kept");
        }

        [Test]
        public void BoxesOfOneTopGoDownInTheirInputOrderHoweverManyAndWhateverSitsBeforeThem()
        {
            // 2 to 40 boxes on one top, side by side (each across all the others), and up to three of other tops put
            // first, last and among them.
            // The view is tall: nothing reaches its bottom.
            // their tops as given, and as they end up among themselves (each clear of the one above it)
            float[] other = { 0f, 30f, 60f }, otherTop = { 0f, 32f, 64f };
            for (int count = 2; count <= 40; count++)
                for (int round = 0; round < 4; round++)
                {
                    int extra = round;
                    var boxes = new List<Rect>(count + extra);
                    var expected = new List<float>(count + extra);
                    // where the others stand in the input: the first, the last, and one among the tied boxes
                    int first = extra > 0 ? 0 : -1, last = extra > 1 ? count + extra - 1 : -2;
                    int middle = extra > 2 ? count / 2 : -3;
                    for (int i = 0, tied = 0; i < count + extra; i++)
                    {
                        if (i == first) { boxes.Add(new Rect(700, other[0], 120, Height)); expected.Add(otherTop[0]); }
                        else if (i == last)
                        {
                            boxes.Add(new Rect(700, other[1], 120, Height));
                            expected.Add(otherTop[1]);
                        }
                        else if (i == middle)
                        {
                            boxes.Add(new Rect(700, other[2], 120, Height));
                            expected.Add(otherTop[2]);
                        }
                        else
                        {
                            boxes.Add(new Rect(100 + 10 * (i % 2), 100, 120, Height));
                            expected.Add(100f + tied * (Height + Gap));
                            tied++;
                        }
                    }
                    string because = count + " boxes of one top, " + extra + " others (round " + round + ")";
                    AssertTops(MessageView.Separate(boxes, 100000f), expected.ToArray(), because);
                }
        }

        [Test]
        public void BoxesAreLaidDownByTopWhateverOrderTheyCameIn()
        {
            // 17 boxes, tops 5 apart (in each other's way), shuffled; whichever came first, the k-th by top goes 32 k
            var random = new System.Random(378);
            for (int round = 0; round < 20; round++)
            {
                var order = new int[17];
                for (int i = 0; i < order.Length; i++) order[i] = i;
                for (int i = order.Length - 1; i > 0; i--)
                {
                    int k = random.Next(i + 1);
                    (order[i], order[k]) = (order[k], order[i]);
                }
                var boxes = new Rect[17];
                var expected = new float[17];
                for (int i = 0; i < boxes.Length; i++)
                {
                    boxes[i] = new Rect(100, 5 * order[i], 120, Height);
                    expected[i] = order[i] * (Height + Gap);
                }
                AssertTops(MessageView.Separate(boxes, 100000f), expected, "round " + round);
            }
        }
    }

    /// <summary>
    /// <c>CtbBar.Get</c> made a row where it found it; <c>CtbBar.Make</c> makes it now. A row's pointer and click
    /// callbacks close over that row, so each is sent the way the bar sent it before.
    /// </summary>
    public sealed class CtbBarMakeTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly Type RowType = typeof(CtbBar).GetNestedType("Entry", BindingFlags.NonPublic)!;

        private static T Field<T>(object on, string name) =>
            (T)on.GetType().GetField(name, Private)!.GetValue(on);

        private static void Set(object on, string name, object? value) =>
            on.GetType().GetField(name, Private)!.SetValue(on, value);

        /// <summary>A pointer type as the bar's code names it (<c>UnityEngine.UIElements.PointerType.mouse</c>):
        /// spelled in full, as another Unity type has the name. The bar compares the event's string with it.</summary>
        private static readonly object Mouse = UnityEngine.UIElements.PointerType.mouse,
            Pen = UnityEngine.UIElements.PointerType.pen;

        private static readonly MethodInfo Handle = typeof(VisualElement)
            .GetMethod("HandleEvent", BindingFlags.NonPublic | BindingFlags.Instance)!;

        /// <summary>How an event stands in its way over the tree; a row's callbacks run on the way up.</summary>
        private static readonly FieldInfo Phase = typeof(EventBase)
            .GetField("<propagationPhase>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!;
        private static readonly object BubbleUp = Enum.Parse(Phase.FieldType, "BubbleUp");

        /// <summary>The event as the panel gives it, with its pointer type set (the bar answers the mouse only), run
        /// over the one element as on the way up: a row here is on no panel, where <c>SendEvent</c> does
        /// nothing.</summary>
        private static void Send(VisualElement target, EventBase evt, object kind)
        {
            evt.GetType().GetProperty("pointerType")!.GetSetMethod(true)!.Invoke(evt, new[] { (string)kind });
            evt.target = target;
            Phase.SetValue(evt, BubbleUp);
            Handle.Invoke(target, new[] { evt });
        }

        private sealed class Bar : IDisposable
        {
            internal readonly List<(int Actor, bool Pick)> Picked = new();
            internal readonly List<int> Hovered = new();
            private readonly BattlePortraits _portraits = new();
            internal readonly CtbBar The;
            internal VisualElement Parent { get; } = new();

            internal Bar()
            {
                The = new CtbBar(Parent, _portraits, (actor, pick) => Picked.Add((actor, pick)), Hovered.Add);
            }

            internal object Get(int key) => FrameCall.Of<Func<int, object>>(The, "Get")(key);
            internal VisualElement Root(object row) => Field<VisualElement>(row, "Root");
            public void Dispose() => _portraits.Dispose();
        }

        private static void Enter(VisualElement root, object kind)
        {
            using var evt = PointerEnterEvent.GetPooled();
            Send(root, evt, kind);
        }

        private static void Leave(VisualElement root, object kind)
        {
            using var evt = PointerLeaveEvent.GetPooled();
            Send(root, evt, kind);
        }

        /// <summary>A click on the row. Whether its callback stops the click there is not seen here: that takes a
        /// panel's way over the tree.</summary>
        private static void Click(VisualElement root)
        {
            using var evt = ClickEvent.GetPooled();
            Send(root, evt, Mouse);
        }

        private static void Pickable(object row, int actor, bool pick)
        {
            Set(row, "Actor", actor);
            Set(row, "Pick", pick);
        }

        [Test]
        public void AMadeRowHoversAndPicksAsItDid()
        {
            using var bar = new Bar();
            var row = bar.Get(5);
            Assert.That(bar.Get(5), Is.SameAs(row), "a row the bar holds is given again, not made twice");
            var root = bar.Root(row);
            Assert.That(Field<IList>(bar.The, "_entries").Count, Is.EqualTo(1), "one row made, on the bar's list");
            Assert.That(root.ClassListContains("ctb-row"), Is.True, "and on the bar");

            Enter(root, Mouse);
            Assert.That(bar.Hovered, Is.Empty, "a row that cannot be picked does not hover");

            Pickable(row, 3, true);
            Enter(root, Pen);
            Assert.That(bar.Hovered, Is.Empty, "a pen does not hover");
            Enter(root, Mouse);
            Assert.That(bar.Hovered, Is.EqualTo(new[] { 3 }), "the mouse hovers the row's actor");
            Leave(root, Pen);
            Assert.That(bar.Hovered, Is.EqualTo(new[] { 3 }), "a pen leaving changes nothing");
            Leave(root, Mouse);
            Assert.That(bar.Hovered, Is.EqualTo(new[] { 3, -1 }), "the mouse leaving ends the hover");

            Enter(root, Mouse);
            Click(root);
            Assert.That(bar.Picked, Is.EqualTo(new[] { (3, true) }), "the click picks the row's actor");
            Pickable(row, 6, true); // the row shows another actor now: the click picks that one
            Click(root);
            Assert.That(bar.Picked[1], Is.EqualTo((6, true)), "the actor as it is at the click");
            Pickable(row, 6, false);
            Click(root);
            Assert.That(bar.Picked.Count, Is.EqualTo(2), "and picks nothing");
        }

        [Test]
        public void TheLeaveOfARowThatIsNotHoveredChangesNothing()
        {
            using var bar = new Bar();
            var first = bar.Get(1); var second = bar.Get(2);
            Pickable(first, 3, true); Pickable(second, 4, true);
            Enter(bar.Root(first), Mouse);
            Enter(bar.Root(second), Mouse);
            Assert.That(bar.Hovered, Is.EqualTo(new[] { 3, 4 }));
            Leave(bar.Root(first), Mouse);
            Assert.That(bar.Hovered, Is.EqualTo(new[] { 3, 4 }),
                "the first row is not the hovered one: its leave is not the hover's end");
            Leave(bar.Root(second), Mouse);
            Assert.That(bar.Hovered, Is.EqualTo(new[] { 3, 4, -1 }));
        }

        [Test]
        public void ARowThatLeftIsGivenAgainNotMadeAgain()
        {
            using var bar = new Bar();
            var row = bar.Get(5);
            bar.Get(9);
            Assert.That(Field<IList>(bar.The, "_entries").Count, Is.EqualTo(2), "two rows made");
            // the first row leaves and its slide ends (Render counts the slide, Tick moves it)
            RowType.GetMethod("Leave", Private)!.Invoke(row, null);
            Set(bar.The, "_animating", 1);
            bar.The.Tick(10f);
            Assert.That(Field<int>(row, "Key"), Is.EqualTo(-1), "off the bar");
            Assert.That(bar.Get(5), Is.SameAs(row), "taken from the free rows");
            Pickable(row, 7, true);
            Assert.That(Field<IList>(bar.The, "_entries").Count, Is.EqualTo(2), "no row made for it");
            Click(bar.Root(row));
            Assert.That(bar.Picked, Is.EqualTo(new[] { (7, true) }), "its callbacks came with it");
        }
    }

    /// <summary>
    /// <c>SaveController.Tick</c>'s worker lambda became the class <c>SaveController.SaveWrite</c>. A write needs the
    /// game, so it runs in a player only: this starts the class itself, beside the lambda it replaced, over the same
    /// inputs, each on a controller of its own.
    /// </summary>
    public sealed class SaveWriteTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private const string FileName = "ffx_001";
        private static readonly Type WriteType =
            typeof(SaveController).GetNestedType("SaveWrite", BindingFlags.NonPublic)!;
        private static readonly byte[] Png = { 137, 80, 78, 71, 13, 10, 26, 10, 0, 1, 2, 3 };

        private string _before = "", _now = "";
        private SaveController _beforeOwner = null!, _nowOwner = null!;

        [SetUp]
        public void SetUp()
        {
            _before = Path.Combine(Path.GetTempPath(), "ffxu-savewrite-before-" + Guid.NewGuid().ToString("N"));
            _now = Path.Combine(Path.GetTempPath(), "ffxu-savewrite-now-" + Guid.NewGuid().ToString("N"));
            _beforeOwner = new SaveController(_before);
            _nowOwner = new SaveController(_now);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_before)) Directory.Delete(_before, true);
            if (Directory.Exists(_now)) Directory.Delete(_now, true);
        }

        /// <summary>Everything a write is given, as <c>Tick</c> gives it when the game hands the packed save
        /// over.</summary>
        private sealed class Given
        {
            internal byte[] Packed = TestSaves.Good(1);
            internal Task<byte[]?>? Thumbnail;
            internal string Metadata = " Besaid, 1h 2m", Label = SaveLibrary.QuickLabel;
            internal string? Protect;
            internal bool Undo, Numbered, Classic;
            internal Task<byte[]>? ThenRead;
            internal SaveEntry? Overwrite;
        }

        /// <summary>The lane's write: the class <c>Tick</c> makes, started as <c>Tick</c> starts it.</summary>
        private static Task<SaveEntry> Lane(SaveController owner, Given g)
        {
            object?[] given =
            {
                owner, g.Packed, g.Thumbnail, g.Metadata, g.Label, g.Protect, g.Undo, g.ThenRead,
                g.Numbered, g.Classic, g.Overwrite,
            };
            var write = Activator.CreateInstance(WriteType, Private, null, given, null)!;
            return (Task<SaveEntry>)WriteType.GetMethod("Start", Private)!.Invoke(write, null)!;
        }

        /// <summary>
        /// The write before the lane: <c>Tick</c>'s lambda for the worker, word for word, over the controller's own
        /// library and picture field (the lambda had <c>this</c>).
        /// </summary>
        private static Task<SaveEntry> Before(SaveController owner, Given g) => Task.Run(async () =>
        {
            var packed = g.Packed; var thumbnail = g.Thumbnail; var metadata = g.Metadata; var label = g.Label;
            string? protect = g.Protect; bool undo = g.Undo; var thenRead = g.ThenRead; var overwrite = g.Overwrite;
            bool numbered = g.Numbered, classic = g.Classic;
            var library = owner.Library;
            // Disk work never depends indefinitely on a GPU callback.
            byte[]? png = thumbnail != null && await Task.WhenAny(thumbnail, Task.Delay(2000)) == thumbnail
                ? await thumbnail : null;
            typeof(SaveController).GetField("_png", Private)!.SetValue(owner, png);
            // a failed read is the load's to report
            if (thenRead != null) { try { await thenRead; } catch (Exception) { } }
            if (!numbered) return library.Save(packed, metadata, png, label, false, protect, undo);
            library.WriteNumbered(classic, overwrite, packed, metadata, png);
            return overwrite ?? new SaveEntry();
        });

        private static SaveEntry Done(Task<SaveEntry> task, string what)
        {
            try { Assert.That(task.Wait(TimeSpan.FromSeconds(30)), Is.True, what + " finished"); }
            catch (AggregateException e) { throw e.GetBaseException(); }
            return task.Result;
        }

        private static byte[]? Picture(SaveController owner) =>
            (byte[]?)typeof(SaveController).GetField("_png", Private)!.GetValue(owner);

        private static byte[] Bytes(string path) => File.ReadAllBytes(path);

        private static bool PictureCame(Given g) =>
            g.Thumbnail != null && g.Thumbnail.Status == TaskStatus.RanToCompletion;

        /// <summary>
        /// The two writes said and wrote the same: the entry, the save, the picture and the controller's picture.
        /// </summary>
        private void AssertSame(SaveEntry was, SaveEntry now, Given g)
        {
            Assert.That(now.Label, Is.EqualTo(was.Label), "the label");
            Assert.That(now.metadata, Is.EqualTo(was.metadata), "the details");
            Assert.That(now.ShortName, Is.EqualTo(was.ShortName), "the short name");
            Assert.That(now.Stock, Is.EqualTo(was.Stock), "a stock save or not");
            bool png = PictureCame(g);
            Assert.That(Picture(_nowOwner), Is.EqualTo(Picture(_beforeOwner)), "the controller's picture");
            Assert.That(Picture(_nowOwner) != null, Is.EqualTo(png), "a picture when the game's came in time");
            if (!g.Numbered)
            {
                Assert.That(was.File, Is.Not.Empty, "the quick save before the lane is on disk");
                Assert.That(now.File, Is.Not.Empty, "the lane's quick save is on disk");
                Assert.That(Bytes(now.File), Is.EqualTo(g.Packed), "the lane's save is the game's bytes");
                Assert.That(Bytes(was.File), Is.EqualTo(g.Packed), "so is the other");
                Assert.That(File.Exists(Preview(was)), Is.EqualTo(png), "before the lane: the picture beside it");
                Assert.That(File.Exists(Preview(now)), Is.EqualTo(png), "the lane's: the picture beside it");
                if (png) Assert.That(Bytes(Preview(now)), Is.EqualTo(Png));
            }
            else
            {
                string wasSlot = Path.Combine(_before, "anywhere", FileName);
                string nowSlot = Path.Combine(_now, "anywhere", FileName);
                Assert.That(File.Exists(wasSlot) && File.Exists(nowSlot), Is.True, "both wrote slot 1");
                Assert.That(Bytes(wasSlot), Is.EqualTo(g.Packed));
                Assert.That(Bytes(nowSlot), Is.EqualTo(g.Packed), "the lane's slot holds the game's bytes");
                Assert.That(Bytes(nowSlot + ".json"), Is.EqualTo(Bytes(wasSlot + ".json")),
                    "the details beside the slot");
                Assert.That(File.Exists(nowSlot + ".png"), Is.EqualTo(png), "the lane's picture beside the slot");
                Assert.That(File.Exists(wasSlot + ".png"), Is.EqualTo(png));
                if (png) Assert.That(Bytes(nowSlot + ".png"), Is.EqualTo(Png));
            }
            if (g.Overwrite != null)
                Assert.That(now, Is.SameAs(g.Overwrite), "a save written over another is that other");
            else Assert.That(now, Is.Not.Null, "a save written to a new slot gives an entry");
        }

        private static string Preview(SaveEntry entry) =>
            Path.Combine(Path.GetDirectoryName(entry.File)!, "preview.png");

        [Test] // the game's picture came in time: the save keeps it
        public void AQuickSaveWithItsPictureIsTheWriteItWas()
        {
            var g = new Given { Thumbnail = Task.FromResult<byte[]?>(Png) };
            AssertSame(Done(Before(_beforeOwner, g), "before"), Done(Lane(_nowOwner, g), "now"), g);
        }

        [Test] // the game's picture never comes: after two seconds the save is written without it
        public void AQuickSaveWhosePictureNeverComesIsTheWriteItWas()
        {
            var g = new Given { Thumbnail = new TaskCompletionSource<byte[]?>().Task };
            Task<SaveEntry> before = Before(_beforeOwner, g), now = Lane(_nowOwner, g); // both wait at once
            AssertSame(Done(before, "before"), Done(now, "now"), g);
        }

        [Test] // "undo a load": written once the load's read has answered, be that in bytes or in a failure
        public void AQuickSaveBeforeALoadWaitsForTheLoadsRead()
        {
            var read = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var g = new Given
            {
                Thumbnail = Task.FromResult<byte[]?>(Png), ThenRead = read.Task, Undo = true, Protect = "abc",
                Label = "Before loading Save 3",
            };
            var task = Lane(_nowOwner, g);
            Assert.That(task.Wait(TimeSpan.FromMilliseconds(150)), Is.False, "still waiting for the read");
            read.SetException(new InvalidOperationException("the read failed"));
            AssertSame(Done(Before(_beforeOwner, g), "before"), Done(task, "now"), g);
        }

        [Test] // to a new slot
        public void ANumberedSaveToANewSlotIsTheWriteItWas()
        {
            var g = new Given { Thumbnail = Task.FromResult<byte[]?>(Png), Numbered = true, Metadata = " Kilika, 3h" };
            AssertSame(Done(Before(_beforeOwner, g), "before"), Done(Lane(_nowOwner, g), "now"), g);
        }

        [Test] // over a save the player chose: that save is the write's answer
        public void ANumberedSaveOverAnotherIsTheWriteItWas()
        {
            var g = new Given
            {
                Numbered = true, Classic = false, Overwrite = new SaveEntry { Stock = true, id = "1" },
            };
            foreach (string root in new[] { _before, _now }) new SaveLibrary(root).WriteNumbered(false, null, g.Packed);
            AssertSame(Done(Before(_beforeOwner, g), "before"), Done(Lane(_nowOwner, g), "now"), g);
        }

        [Test] // Tick takes a finished write the next frame: what it tells, hands on, and the picture it keeps
        public void TickTellsOfAFinishedWriteAndKeepsItsPicture()
        {
            var g = new Given { Thumbnail = Task.FromResult<byte[]?>(Png) };
            var write = Lane(_nowOwner, g);
            var entry = Done(write, "now");
            var notices = new List<string?>(); var done = new List<SaveEntry?>();
            _nowOwner.Notice += notices.Add;
            _nowOwner.QuickSaveDone += done.Add;
            typeof(SaveController).GetField("_write", Private)!.SetValue(_nowOwner, write);
            FrameCall.Of<Action<FfxGame>>(_nowOwner, "Tick")(null!);
            Assert.That(notices, Is.EqualTo(new[] { SaveRules.QuickSavedNotice(entry) }), "the notice is the save's");
            Assert.That(done, Is.EqualTo(new SaveEntry?[] { entry }), "the save is handed on");
            Assert.That(_nowOwner.LastPicture, Is.EqualTo(Png), "the picture of the quick save");
            Assert.That(Picture(_nowOwner), Is.Null, "handed over once");
            var field = typeof(SaveController).GetField("_write", Private)!;
            Assert.That(field.GetValue(_nowOwner), Is.Null, "no write in flight");
        }
    }

    /// <summary>
    /// <c>LoadingView</c> asked <c>ShowcaseMemory.Pick</c> with a lambda over the library on every frame of the loading
    /// screen; it hands it <c>PickHeld(library)</c> now.
    /// </summary>
    public sealed class ShowcasePickHeldTests
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>A library that is only its table of loaded models (LoadingScreenTests has the same).</summary>
        private static ClassicLibrary LibraryHolding(ISet<string> models)
        {
            var library = (ClassicLibrary)FormatterServices.GetUninitializedObject(typeof(ClassicLibrary));
            var assets = new Dictionary<(string, string), Task<ClassicLibrary.Asset?>>();
            foreach (string model in models)
                assets[("chr", model)] = Task.FromResult<ClassicLibrary.Asset?>(
                    (ClassicLibrary.Asset)FormatterServices.GetUninitializedObject(typeof(ClassicLibrary.Asset)));
            typeof(ClassicLibrary).GetField("_assets", Fields)!.SetValue(library, assets);
            return library;
        }

        private static Actor Actor(ushort slot, string model, short parent) =>
            new Actor { Slot = slot, Model = model, Parent = parent };

        [Test]
        public void IsPickOverWhatTheLibraryHoldsOverManyRooms()
        {
            string[] models = { "c002", "m334", "w041", "w042", "w043", "f002", "f003" };
            string[] names = { "", "Brotherhood", "", "", "Nirvana", "", "" };
            var random = new System.Random(379);
            for (int room = 0; room < 40; room++)
            {
                var memory = new ShowcaseMemory();
                for (int visit = 0; visit < 3; visit++)
                {
                    var actors = new Actor[random.Next(1, 7)];
                    for (int i = 0; i < actors.Length; i++)
                    {
                        int m = random.Next(models.Length);
                        actors[i] = Actor((ushort)i, models[m], (short)(models[m][0] == 'w' ? 0 : -1));
                    }
                    memory.Note(actors, member => member < names.Length ? names[member] : "");
                }
                for (int round = 0; round < 6; round++)
                {
                    // round 0 holds nothing
                    var held = new HashSet<string>(models.Where(m => round > 0 && random.Next(2) == 0));
                    string? except = round % 3 == 0 ? null : models[random.Next(models.Length)];
                    string because = "room " + room + ", round " + round + ", held " + held.Count + ", skip " + except;
                    Assert.That(memory.PickHeld(LibraryHolding(held), except),
                        Is.SameAs(memory.Pick(held.Contains, except)), because);
                }
            }
        }
    }
    /// <summary>
    /// <c>ClickToMoveController.EnsureNav</c> asks for a room's walk mesh on a worker. In a room whose map has none
    /// the read answers "none", and the next frame asked again: a task and its closure a frame, in a room that never
    /// gets a mesh (lane B378's review).
    /// </summary>
    public sealed class ClickToMoveNavReadTests
    {
        private const string Level = "/map/azit/azit07/";
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        /// <summary>A pointer control in a field room whose read has answered, not taken yet: no walk mesh.</summary>
        private static ClickToMoveController RoomWithoutAWalkMesh(out Snapshot s, bool failed = false)
        {
            var move = FrameCall.Bare<ClickToMoveController>();
            s = new Snapshot();
            s.World.Level = Level;
            s.World.Map = 281;
            FrameCall.Set(move, "_navLoadingLevel", Level);
            FrameCall.Set(move, "_navLoadingMap", 281);
            FrameCall.Set(move, "_navLoading", failed
                ? Task.FromException<WalkMeshNav?>(new IOException("the read failed"))
                : Task.FromResult<WalkMeshNav?>(null));
            return move;
        }

        private static Action<FfxGame, Snapshot> Ensure(ClickToMoveController move) =>
            FrameCall.Of<Action<FfxGame, Snapshot>>(move, "EnsureNav");

        private static Action<Snapshot> Poll(ClickToMoveController move) =>
            FrameCall.Of<Action<Snapshot>>(move, "PollNavTask");

        /// <summary>The room's read in flight (null when none is).</summary>
        private static Task<WalkMeshNav?>? Reading(ClickToMoveController move) =>
            (Task<WalkMeshNav?>?)typeof(ClickToMoveController).GetField("_navLoading", Any)!.GetValue(move);

        [TestCase(false)] // the map's data has no walk mesh
        [TestCase(true)] // the read failed
        public void AFrameAfterTheReadGaveNoMeshAllocatesNothing(bool failed)
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var move = FrameCall.Bare<ClickToMoveController>();
            var s = new Snapshot();
            s.World.Level = Level;
            s.World.Map = 281;
            FrameCall.Set(move, "_navLoadingLevel", Level);
            FrameCall.Set(move, "_navLoadingMap", 281);
            var answered = failed
                ? Task.FromException<WalkMeshNav?>(new IOException("the read failed"))
                : Task.FromResult<WalkMeshNav?>(null);
            // the read's field, set through a delegate made once (a call through it makes nothing)
            var loading = typeof(ClickToMoveController).GetField("_navLoading", Any)!;
            var set = (Action<object, object?>)Delegate.CreateDelegate(
                typeof(Action<object, object?>), loading, "SetValue");
            var ensure = Ensure(move);
            var poll = Poll(move);
            // a frame: the room's read has answered "none"; the answer is taken, then the room is asked for its mesh
            void frame() { set(move, answered); poll(s); ensure(null!, s); }
            Assert.That(FrameCall.BytesOf(frame), Is.EqualTo(0L),
                "a frame of a room whose read gave no walk mesh asks for none");
        }

        [Test]
        public void TheRoomIsAskedAgainASecondLaterAndANewRoomAtOnce()
        {
            var move = RoomWithoutAWalkMesh(out var s);
            var ensure = Ensure(move);
            Poll(move)(s);
            ensure(null!, s);
            Assert.That(Reading(move), Is.Null, "not at once: the room was just answered");
            typeof(ClickToMoveController).GetField("_navNoneAt", Any)!.SetValue(move,
                Stopwatch.GetTimestamp() - 2 * Stopwatch.Frequency);
            var again = Reading(move);
            ensure(null!, s);
            Assert.That(Reading(move), Is.Not.Null.And.Not.SameAs(again), "a second later the room is asked again");

            var next = RoomWithoutAWalkMesh(out var s2);
            s2.World.Level = "/map/azit/azit03/"; // the pointer moved on before the answer was taken
            Poll(next)(s2);
            Ensure(next)(null!, s2);
            Assert.That(Reading(next), Is.Not.Null, "another room is asked at once");
        }
    }
}
