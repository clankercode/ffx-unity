#nullable enable
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.Saves;
using FFXU.Runtime.Setup;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B378 (tick-closures): the census's other per-frame methods. Each held a lambda that took the call's own
    /// inputs with it, and C# makes a method's closures on entering the method: every frame paid for work that starts on
    /// a few frames (a save being written, a room's walls being read, a portrait's colours being read back). These hold
    /// the ways a frame takes again and again to 0 B, read through the player's own allocation counter
    /// (<see cref="AutosaveKeeperTickTests"/> has the first of the census). The methods are private: each is called
    /// through a delegate made once, as its caller calls it every frame.
    /// </summary>
    internal static class FrameCall
    {
        /// <summary>The calls one window holds: a small object a call is many for the counter to count at once.</summary>
        internal const int Calls = 4096;
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        /// <summary>A delegate bound to <paramref name="target"/> for its instance method <paramref name="name"/>, however
        /// private. A call through it allocates nothing of its own, which a <see cref="MethodInfo.Invoke"/> would.</summary>
        internal static T Of<T>(object target, string name) where T : Delegate =>
            (T)Delegate.CreateDelegate(typeof(T), target, target.GetType().GetMethod(name, Any)!);

        /// <summary>A <see cref="MonoBehaviour"/> of type <typeparamref name="T"/> made without Unity: no GameObject, so
        /// no <c>Awake</c> (the cameras' one makes itself the instance and rows on the F12 panel). Nothing on the ways
        /// measured here asks Unity for anything.</summary>
        internal static T Bare<T>() where T : MonoBehaviour => (T)FormatterServices.GetUninitializedObject(typeof(T));

        internal static void Set(object target, string field, object? value) =>
            target.GetType().GetField(field, Any)!.SetValue(target, value);

        /// <summary>
        /// The least bytes of the counter's windows, each of <see cref="Calls"/> calls. The first call is run outside the
        /// windows: a first use inside the method may allocate once.
        /// </summary>
        internal static long BytesOf(Action call)
        {
            call();
            return Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < Calls; i++) call();
                return AllocCounter.Since(before);
            });
        }
    }

    public sealed class FrameCallTests
    {
        private object? _kept;
        private void Plant() => _kept = new object();

        [Test]
        public void TheWindowCountsASmallObjectACall()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var plant = FrameCall.Of<Action>(this, "Plant");
            Assert.That(FrameCall.BytesOf(plant), Is.GreaterThan(0L),
                "one small object a call is seen through a made delegate, so the zeros below are the code's");
        }
    }

    /// <summary>
    /// <c>SaveController.Tick</c> runs every frame (<c>Ui</c> calls it). Its lambda for the write's worker took the call's
    /// packed save, picture, label and the rest with it: every frame with nothing to save paid for the frames a save is
    /// written on.
    /// </summary>
    public sealed class SaveControllerTickTests
    {
        private string _root = "";

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-save-tick-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        [Test]
        public void AFrameWithNothingToSaveAllocatesNothing()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var saves = new SaveController(_root);
            var tick = FrameCall.Of<Action<FfxGame>>(saves, "Tick");
            Assert.That(FrameCall.BytesOf(() => tick(null!)), Is.EqualTo(0L),
                "Tick on a frame with no save to write, none being written and no load asked for");
        }
    }

    /// <summary>
    /// <c>CameraModes.EnsureWalk</c> runs on every frame of the first and third person views. Its lambda for the worker
    /// took the room with it.
    /// </summary>
    public sealed class CameraModesEnsureWalkTests
    {
        [TestCase(false)] // the room is known and its walls are in: every frame of a room but its first and its load's last
        [TestCase(true)] // the room's walls are being read: the frames from the room's first to the load's end
        public void AFrameInAKnownRoomAllocatesNothing(bool loading)
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var modes = FrameCall.Bare<CameraModes>();
            var s = new Snapshot();
            s.World.Level = "/map/azit/azit03/";
            s.World.Map = 280;
            FrameCall.Set(modes, "_walkLevel", s.World.Level);
            FrameCall.Set(modes, "_walkMap", (int)s.World.Map);
            if (loading)
            {
                // a load that never answers: no worker runs, and the frame takes the way it takes while one is in flight
                FrameCall.Set(modes, "_walkLoading", new TaskCompletionSource<(WalkGeometry?, MapExit[])>().Task);
            }
            var ensure = FrameCall.Of<Action<Snapshot>>(modes, "EnsureWalk");
            Assert.That(FrameCall.BytesOf(() => ensure(s)), Is.EqualTo(0L), "EnsureWalk on a frame with the room known");
        }
    }

    /// <summary>
    /// <c>ClickToMoveController.EnsureNav</c> runs while click-to-move is on, with and without a field room to walk. Its
    /// lambda for the worker took the room with it.
    /// </summary>
    public sealed class ClickToMoveEnsureNavTests
    {
        [TestCase("/btlmap/bika/bika00_a/")] // a battle arena: no field room, the way out on the first line
        [TestCase("/map/azit/azit07/")] // a field room whose walk mesh is being read: the frames from the room's first to the load's end
        public void AFrameAllocatesNothing(string level)
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var move = FrameCall.Bare<ClickToMoveController>();
            var s = new Snapshot();
            s.World.Level = level;
            s.World.Map = 281;
            if (level.StartsWith("/map/", StringComparison.Ordinal))
            {
                // a load that never answers: no worker runs, and the frame takes the way it takes while one is in flight
                FrameCall.Set(move, "_navLoadingLevel", level);
                FrameCall.Set(move, "_navLoadingMap", (int)s.World.Map);
                FrameCall.Set(move, "_navLoading", new TaskCompletionSource<WalkMeshNav?>().Task);
            }
            var ensure = FrameCall.Of<Action<FfxGame, Snapshot>>(move, "EnsureNav");
            Assert.That(FrameCall.BytesOf(() => ensure(null!, s)), Is.EqualTo(0L), "EnsureNav on a frame of " + level);
        }
    }

    /// <summary>
    /// <c>BattlePortraits.Probe</c> runs after the portrait draws of every battle frame. Its lambda for the read-back's
    /// answer took the slot with it, and was made on the frames with no slot to read as well.
    /// </summary>
    public sealed class BattlePortraitsProbeTests
    {
        [Test]
        public void AFrameWithNoSlotToReadAllocatesNothing()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var portraits = new BattlePortraits();
            try
            {
                var probe = FrameCall.Of<Action<CommandBuffer>>(portraits, "Probe");
                Assert.That(FrameCall.BytesOf(() => probe(null!)), Is.EqualTo(0L), "Probe on a frame with no slot to read back");
            }
            finally { portraits.Dispose(); }
        }
    }

    /// <summary>
    /// <c>LoadingView.WantSpare</c> is asked on every frame of the loading screen that is not waiting. Its two lambdas
    /// for the model to turn took the library with them.
    /// </summary>
    public sealed class LoadingViewWantSpareTests
    {
        /// <summary>The private method's shape: its delegate is open, with the view as the first argument.</summary>
        internal delegate string? WantSpare(LoadingView view, ClassicLibrary library, ShowcaseMemory memory, out string label);

        [Test]
        public void AFrameOfTheLoadingScreenAllocatesNothing()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var view = new LoadingView(new VisualElement());
            try
            {
                var method = typeof(LoadingView).GetMethod("WantSpare", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var want = (WantSpare)Delegate.CreateDelegate(typeof(WantSpare), null, method);
                var memory = new ShowcaseMemory();
                Assert.That(FrameCall.BytesOf(() => want(view, null!, memory, out _)), Is.EqualTo(0L),
                    "WantSpare on a frame of the loading screen");
            }
            finally { view.Dispose(); }
        }
    }
}
