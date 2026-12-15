#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B377 (maproom-alloc): <c>MapView.LoadRoom</c> runs every frame, in every room. It held two lambdas for the
    /// loads' work, and they took the frame's inputs with them: C# makes a method's closures on entering the method,
    /// so every frame allocated for work that starts on a few frames of a room's life (64 B a frame in every phase of
    /// the player's map bench; the B371 review, finding 6). These hold the ways out of it that a frame takes again and
    /// again to 0 B, read through the player's own allocation counter.
    /// </summary>
    public sealed class MapViewLoadRoomTests
    {
        // public and non-public, instance and static: MapView.Instance is a public static property with a private setter
        private const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
        /// <summary>The frames one window holds: a small object a frame is many for the collector to count at once.</summary>
        private const int Frames = 4096;
        private const string Level = "/map/azit/azit03/";
        private const int Map = 280;

        private GameObject? _go;
        private MapView? _previous;
        private MapView _view = null!;

        [SetUp]
        public void MakeView()
        {
            _previous = MapView.Instance;
            _go = new GameObject("MapView LoadRoom test");
            _view = _go.AddComponent<MapView>();
        }

        [TearDown]
        public void DropView()
        {
            // Awake may have made this the instance, and OnDestroy does not run on every edit-mode teardown
            typeof(MapView).GetProperty("Instance", Private)!.SetValue(null, _previous);
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
        }

        private static Snapshot Frame(string level = Level, int map = Map)
        {
            var s = new Snapshot();
            s.World.Level = level;
            s.World.Map = (ushort)map;
            s.World.Language = 1; // US English
            return s;
        }

        private void Set(string field, object? value) => typeof(MapView).GetField(field, Private)!.SetValue(_view, value);

        /// <summary>
        /// The least bytes of the counter's windows, each of <see cref="Frames"/> frames of <see cref="MapView.LoadRoom"/>
        /// with no game (nothing on these ways reads it). The first frame is run outside the windows: a first use
        /// inside the method may allocate once.
        /// </summary>
        private static long BytesOf(MapView view, Snapshot s, bool mapIn)
        {
            view.LoadRoom(null!, s, mapIn);
            return Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < Frames; i++) view.LoadRoom(null!, s, mapIn);
                return AllocCounter.Since(before);
            });
        }

        [Test]
        public void TheWindowCountsASmallObjectAFrame()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            object? kept = null;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < Frames; i++) kept = new object();
                return AllocCounter.Since(before);
            });
            GC.KeepAlive(kept);
            Assert.That(bytes, Is.GreaterThan(0), "one small object a frame is seen, so the zeros below are the code's");
        }

        [Test]
        public void ARoomThatIsReadyAllocatesNothingFrameAfterFrame()
        {
            // the steady path: from the load's end to the room's end, every frame. Nothing is to start (the place
            // names are this language's and the room is in), so nothing may be made
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var s = Frame();
            Set("_level", s.World.Level);
            Set("_map", Map);
            Set("_placesLanguage", MessageView.LanguageCode(s.World.Language));
            Set("_roomReady", true);
            Assert.That(BytesOf(_view, s, mapIn: true), Is.EqualTo(0L), "LoadRoom on a frame with the room ready");
        }

        [TestCase(false, Level)] // the title, a battle, a movie: the 3D view has no map of this level in
        [TestCase(true, "/btlmap/bika/bika00_a/")] // a battle arena: a level that is no field room
        public void WhereThereIsNoRoomWithAMapItAllocatesNothing(bool mapIn, string level)
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            // the view still holds another room: the first frame forgets it, and every frame after has nothing to do
            Set("_level", "/map/azit/azit07/");
            Set("_map", 281);
            Assert.That(BytesOf(_view, Frame(level), mapIn), Is.EqualTo(0L), "LoadRoom where the room's map is not to be read");
        }

        [TestCase(false)] // the room's data is being read: the frames from a room's start to its load's end
        [TestCase(true)] // the room is ready and the place names are still being read: a language change in a room
        public void WhileALoadIsInFlightItAllocatesNothing(bool roomReady)
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var s = Frame();
            Set("_level", s.World.Level);
            Set("_map", Map);
            Set("_roomReady", roomReady);
            // loads that never answer: no worker runs, and the frame takes the way it takes while one is in flight
            Set("_loadingPlaces", new TaskCompletionSource<Dictionary<int, string>>().Task);
            Set("_loading", new TaskCompletionSource<(MapData? Data, WalkGeometry? Walk)>().Task);
            Assert.That(BytesOf(_view, s, mapIn: true), Is.EqualTo(0L), "LoadRoom while a load is in flight");
        }
    }
}
