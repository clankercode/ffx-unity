// FFXU (lane B463a, airship-world-map): the board host's facts (METHOD.md step 3). On the NavMap room the list is
// "shown" exactly when one of the game's list layers (10..12) is on, the question is layer 29, and the NavMap read is
// B400's ffxu_completion_navmap record (FfxGame.CompletionNavMap, one native read, parsed here). Without a read
// (no reader, no game, or the record says inactive) the board never takes over the game's own list.
using FFXU.Api;
using FFXU.Runtime.AirshipMap;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class AirshipMapBoardHostTests
    {
        private static Snapshot Room(int map, params int[] shownLayers)
        {
            var s = new Snapshot();
            s.World.Map = (ushort)map;
            s.Layers.Valid = true;
            s.Layers.Scene = 3;
            for (short id = 1; id <= 40; id++)
            {
                bool shown = System.Array.IndexOf(shownLayers, (int)id) >= 0;
                s.Layers.Entries.Add(new LayerEntry { Scene = 3, Id = id, Shown = shown });
            }
            s.Layers.Entries.Add(new LayerEntry { Scene = 4, Id = 11, Shown = true }); // another scene's layer 11
            return s;
        }

        private static NavMapRead Live() => new NavMapRead(true, 2, 5, 21);

        [Test]
        public void TheListIsShownByAnyOfLayersTenToTwelve()
        {
            foreach (int layer in new[] { 10, 11, 12 })
            {
                var f = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 1, layer), Live);
                Assert.That(f.OnNavMap && f.ListShown, Is.True, "layer " + layer);
                Assert.That(f.AskShown, Is.False);
            }
            var main = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 1, 9, 13), Live);
            Assert.That(main.ListShown, Is.False, "the main buttons: neighbours of the list layers are not the list");
        }

        [Test]
        public void AnotherScenesLayerIsNotTheList()
        {
            var f = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 1), Live);
            Assert.That(f.ListShown, Is.False, "layer 11 of scene 4 does not count while scene 3 is up");
        }

        [Test]
        public void TheGamesQuestionIsLayerTwentyNine()
        {
            var f = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11, 29), Live);
            Assert.That(f.AskShown, Is.True);
        }

        [Test]
        public void OffTheNavMapNothingIsOn()
        {
            var f = AirshipMapBoardHost.FactsOf(Room(194, 10, 11, 29), Live);
            Assert.That(f.OnNavMap || f.ListShown || f.AskShown || f.Read.Active, Is.False, "the bridge (194) is not the NavMap");
            var loading = Room(AirshipMapData.NavMapRoom, 11);
            loading.World.MapChange = true;
            Assert.That(AirshipMapBoardHost.FactsOf(loading, Live).OnNavMap, Is.False, "a map change in progress");
            Assert.That(AirshipMapBoardHost.FactsOf(null, Live).OnNavMap, Is.False);
        }

        [Test]
        public void WithoutAReaderTheBoardNeverTakesTheList()
        {
            var flow = new NavMapBoardFlow();
            var s = Room(AirshipMapData.NavMapRoom, 11);
            for (int f = 0; f < 120; f++)
            {
                var a = flow.Tick(AirshipMapBoardHost.FactsOf(s, null), f / 60.0);
                Assert.That(a.ShowBoard || a.HoldInput || a.TapScan != 0, Is.False, "frame " + f);
            }
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Off));
        }

        private static byte[] Record(uint active, int row, int lastRow, int dest, int map = 382, int length = 20)
        {
            var b = new byte[length];
            void Put(int at, int v) { if (at + 4 <= b.Length) System.BitConverter.GetBytes(v).CopyTo(b, at); }
            Put(0, (int)active); Put(4, row); Put(8, lastRow); Put(12, dest); Put(16, map);
            return b;
        }

        [Test]
        public void TheNavMapRecordIsReadAtB400sOffsets()
        {
            // ffxu_completion_navmap: u32 active @0, i32 row @4 (v7), i32 last_row @8 (v16), i32 dest @12 (v18[row]),
            // i32 map @16 (FfxGame.CompletionNavMapBytes = 20).
            Assert.That(FFXU.Interop.FfxGame.CompletionNavMapBytes, Is.EqualTo(20));
            Assert.That(NavMapRead.RecordBytes, Is.EqualTo(FFXU.Interop.FfxGame.CompletionNavMapBytes));
            var r = NavMapRead.Parse(Record(1, 3, 9, 21));
            Assert.That(r.Active, Is.True);
            Assert.That(r.Row, Is.EqualTo(3));
            Assert.That(r.LastRow, Is.EqualTo(9));
            Assert.That(r.DestId, Is.EqualTo(21));
            var other = NavMapRead.Parse(Record(7, 0, 0, 1));
            Assert.That(other.Active && other.Row == 0 && other.LastRow == 0 && other.DestId == 1, Is.True,
                "any non-zero active word, the first row of a one-row list");
        }

        [Test]
        public void AnInactiveShortOrInconsistentRecordIsNoRead()
        {
            Assert.That(NavMapRead.Parse(Record(0, 3, 9, 21)).Active, Is.False, "active word 0: the NavMap is shut");
            Assert.That(NavMapRead.Parse(Record(1, 3, 9, 21, length: 16)).Active, Is.False, "a short record");
            Assert.That(NavMapRead.Parse(null).Active, Is.False);
            Assert.That(NavMapRead.Parse(Record(1, 10, 9, 21)).Active, Is.False, "row past the last row");
            Assert.That(NavMapRead.Parse(Record(1, -1, 9, 21)).Active, Is.False, "negative row");
            Assert.That(NavMapRead.Parse(Record(1, 3, 9, 0)).Active, Is.False, "destination 0");
            Assert.That(NavMapRead.Parse(Record(1, 3, 9, 27)).Active, Is.False, "destination past 26");
            Assert.That(NavMapRead.Parse(Record(1, 3, 9, 21)).Equals(default(NavMapRead)), Is.False);
            Assert.That(NavMapRead.Parse(Record(0, 3, 9, 21)).Equals(default(NavMapRead)), Is.True,
                "no read carries no row: the lock-step learns nothing from it");
        }

        [Test]
        public void TheHostReadsTheGameByDefault()
        {
            // B400 landed: the board's source is the one native read (FfxGame.CompletionNavMap), wired by default; without
            // a started game (EditMode) it reads inactive, so the board still never shows here.
            Assert.That(AirshipMapBoardHost.NavMapReader, Is.Not.Null);
            Assert.That(AirshipMapBoardHost.NavMapReader!.Method.Name, Is.EqualTo(nameof(AirshipMapBoardHost.ReadGame)));
            Assert.That(AirshipMapBoardHost.ReadGame().Active, Is.False, "no game in EditMode");
        }

        [Test]
        public void NoNativeReadWhileTheScreenIsShut()
        {
            // Review: FactsOf read the game (a native call) on every frame on map 382, even with its list shut,
            // where no read can be used. The read is taken only while the list is shown (and not asking).
            int reads = 0;
            NavMapRead Counting() { reads++; return Live(); }
            var shut = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom), Counting);
            Assert.That(shut.Read.Active, Is.False);
            Assert.That(reads, Is.Zero, "no read while the game's list is shut");
            AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11), Counting);
            Assert.That(reads, Is.EqualTo(1), "one read with the list shown");
            AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11, 29), Counting);
            Assert.That(reads, Is.EqualTo(1), "no read while the question is up");
        }

        [Test]
        public void TheWholeListIsReadOnlyWithAUsableCursorRead()
        {
            // Lane B463b: the game's whole list (ffxu_completion_navmap_list) is read on the frames the cursor read is
            // used, never with the list shut or the question up, and by default from the game.
            Assert.That(AirshipMapBoardHost.NavMapListReader, Is.Not.Null);
            Assert.That(AirshipMapBoardHost.NavMapListReader!.Method.Name,
                Is.EqualTo(nameof(AirshipMapBoardHost.ReadGameList)));
            int lists = 0;
            int Five(byte[] ids) { lists++; ids[0] = 26; ids[1] = 16; ids[2] = 21; ids[3] = 4; ids[4] = 5; return 5; }
            var shut = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom), Live, true, Five);
            var ask = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11, 29), Live, true, Five);
            Assert.That(lists, Is.Zero, "no list read with the list shut or the question up");
            Assert.That(shut.ListCount + ask.ListCount, Is.Zero);
            var f = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11), Live, true, Five);
            Assert.That(lists, Is.EqualTo(1));
            Assert.That(f.ListCount, Is.EqualTo(5));
            Assert.That(f.List![2], Is.EqualTo(21));
            var none = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11), Live, true, _ => 0);
            Assert.That(none.ListCount, Is.Zero, "no list (an older native library): row by row as before");
            var odd = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11), Live, true, _ => 500);
            Assert.That(odd.ListCount, Is.EqualTo(AirshipMapBoardHost.ListMax), "a count past the buffer is clamped");
        }

        [Test]
        public void WhileTheGameAsksTheReadIsNotTheList()
        {
            // Live (live-chain-6): with the question (layer 29) up, B400's record reads row 0 of last row 1, the script's
            // two answers, so v18[row] names the list's first row, not the destination asked about.
            NavMapRead question() => new NavMapRead(true, 0, 1, 16);
            var f = AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11, 29), question);
            Assert.That(f.AskShown, Is.True);
            Assert.That(f.Read.Active, Is.False, "the question's cursor is no read of the list");
            Assert.That(AirshipMapBoardHost.FactsOf(Room(AirshipMapData.NavMapRoom, 11), Live).Read.Active, Is.True);
        }

        [Test]
        public void TheQuestionDoesNotUnlearnTheList()
        {
            // The lock-step learns which destination each row holds; the game's question must not wipe that (a read of
            // another length is another list), or every pick after a No explores the list again from scratch.
            // live-chain-7: the read turns to the answers a few frames before layer 29 is in the snapshot ("lagging").
            var flow = new NavMapBoardFlow();
            int row = 0;
            int[] list = { 16, 1, 2, 19 };
            bool asking = false, lagging = false;
            NavMapRead Reader() => asking || lagging ? new NavMapRead(true, 0, 1, 16)
                : new NavMapRead(true, row, list.Length - 1, list[row]);
            BoardFacts Facts() => AirshipMapBoardHost.FactsOf(asking ? Room(AirshipMapData.NavMapRoom, 11, 29)
                : Room(AirshipMapData.NavMapRoom, 11), Reader);
            double t = 0;
            BoardAction Tick() { var a = flow.Tick(Facts(), t); t += 0.05; return a; }

            Tick();
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.Board));
            Assert.That(flow.Choose(1), Is.True);
            for (int i = 0; i < 40 && flow.Phase == BoardPhase.Driving; i++)
            {
                var a = Tick();
                if (a.TapScan == NavMapLockStep.DownScan) row++;
                else if (a.TapScan == NavMapLockStep.UpScan) row--;
            }
            Assert.That(flow.Phase, Is.EqualTo(BoardPhase.GameAsks));
            Assert.That(flow.LockStep.RowOf(1), Is.EqualTo(1));
            lagging = true;
            for (int i = 0; i < 7; i++) Tick();
            lagging = false;
            asking = true;
            for (int i = 0; i < 10; i++) Tick();
            Assert.That(flow.LockStep.RowOf(1), Is.EqualTo(1), "the question's two-answer read unlearned the list");
            Assert.That(flow.LockStep.RowOf(16), Is.EqualTo(0));
        }

        [Test]
        public void TheArrowKeysAreFreeOnlyWithNoTapOfEitherInFlight()
        {
            // live-chain-8: a tap asked for while the last one was still held or in its release gap was refused by
            // TapUpdatesIfIdle, and the lock-step then waited a retap window per row. The board's facts say when the input
            // takes an Up/Down tap: neither key queued, held or releasing (one tap in flight, whichever way it went).
            const int Up = NavMapLockStep.UpScan, Down = NavMapLockStep.DownScan;
            foreach (int scan in new[] { Down, Up })
            {
                var input = new FFXU.Runtime.GameInput();
                Assert.That(AirshipMapBoardHost.KeysFree(input, 1.0), Is.True, "nothing in flight");
                Assert.That(input.TapUpdatesIfIdle(scan, 2, quiet: true, now: 1.0), Is.True);
                Assert.That(AirshipMapBoardHost.KeysFree(input, 1.0), Is.False, "queued: " + scan);
                input.StepPacedTap(scan, 10, 1.02, focused: true, paused: false);
                Assert.That(AirshipMapBoardHost.KeysFree(input, 1.02), Is.False, "held: " + scan);
                input.StepPacedTap(scan, 12, 1.08, focused: true, paused: false);
                Assert.That(AirshipMapBoardHost.KeysFree(input, 1.08), Is.False, "released, in its gap: " + scan);
                input.StepPacedTap(scan, 14, 1.15, focused: true, paused: false);
                Assert.That(AirshipMapBoardHost.KeysFree(input, 1.15), Is.True, "the gap is over: " + scan);
            }
            var s = Room(AirshipMapData.NavMapRoom, 11);
            Assert.That(AirshipMapBoardHost.FactsOf(s, Live, keysFree: false).KeysFree, Is.False, "the facts carry it");
            Assert.That(AirshipMapBoardHost.FactsOf(s, Live, keysFree: true).KeysFree, Is.True);
        }

        [Test]
        public void TheProbeReadsTheArrowCardNotTheFirstActor()
        {
            var s = Room(AirshipMapData.NavMapRoom, 11);
            s.Actors.Add(new Actor { Model = "c000", Position = new UnityEngine.Vector3(1f, 2f, 3f) });
            s.Actors.Add(new Actor { Model = AirshipMapArrowProbe.ArrowModel, Position = new UnityEngine.Vector3(40f, -5f, 7f) });
            Assert.That(AirshipMapArrowProbe.ArrowAt(s, out var at), Is.True);
            Assert.That(at, Is.EqualTo(new UnityEngine.Vector3(40f, -5f, 7f)));
            Assert.That(AirshipMapArrowProbe.ArrowAt(Room(AirshipMapData.NavMapRoom), out _), Is.False, "no arrow card");
        }

        [Test]
        public void EveryDiscoverablePlaceCarriesItsListId()
        {
            var places = AirshipMapData.BuildPlaces(0x07f5, null);
            foreach (var p in places)
            {
                Assert.That(NavMapDestinations.IsListId(p.DestId), Is.True, p.Id);
                Assert.That(NavMapDestinations.BitOf(p.DestId), Is.EqualTo(p.Bit), p.Id);
                Assert.That(NavMapDestinations.Map(p.DestId), Is.EqualTo(p.Map), p.Id);
            }
        }
    }
}
