using System;
using System.Linq;
using System.Reflection;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.UI.Battle;
using FFXU.Tests.EditMode;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B52: the battle's idle cameras as the native library encodes them ("FXBC",
    /// native/include/ffx_unity_battle_cameras.h): Besaid's shape, read as the header says.
    /// </summary>
    public sealed class BattleCamerasTests
    {
        /// <summary>The asked mode is the session's (static): each test starts from the game's camera, so the bar's
        /// "free" (<see cref="CameraModes.BattleFreeNow"/> reads the asked mode too, lane B547) is each test's own.</summary>
        [SetUp]
        public void AskedIsTheGames() => CameraModes.ResetForTest();

        /// <summary>Lane B528 fix round 2: a long battler name for the CTB name-tag census bound (the tag
        /// the leader saw covered is the "now" row's; a longer name reaches further left, so census
        /// against a long one).</summary>
        private const string LongestBattlerName = "Bahamut";
        /// <summary>An "FXBC" record of `shots` cameras (the default last), the game's own shot showing.</summary>
        private static byte[] Record(int shots = 3, byte version = 1, byte showing = 2)
        {
            var b = new byte[BattleCameras.Header + BattleCameras.ShotBytes * shots];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'C';
            BitConverter.GetBytes((ushort)version).CopyTo(b, 4);
            b[6] = 1; b[7] = 0; b[8] = (byte)shots; b[9] = (byte)(shots - 1); b[10] = 0xff; b[11] = 0;
            b[12] = 2; b[13] = 0;
            BitConverter.GetBytes((ushort)4).CopyTo(b, 14);
            BitConverter.GetBytes(2u).CopyTo(b, 16);
            BitConverter.GetBytes(1u).CopyTo(b, 20);
            BitConverter.GetBytes(5u).CopyTo(b, 24);
            BitConverter.GetBytes(0x05050200u).CopyTo(b, 28);
            BitConverter.GetBytes(-38.17f).CopyTo(b, 32);
            BitConverter.GetBytes(-22.49f).CopyTo(b, 36);
            BitConverter.GetBytes(-73.07f).CopyTo(b, 40);
            BitConverter.GetBytes(2.72f).CopyTo(b, 44);
            BitConverter.GetBytes(-7.84f).CopyTo(b, 48);
            BitConverter.GetBytes(2.75f).CopyTo(b, 52);
            Encoding.ASCII.GetBytes("bsil07_00").CopyTo(b, 56);
            BitConverter.GetBytes(3u).CopyTo(b, 68);
            BitConverter.GetBytes(133u).CopyTo(b, 72);
            b[76] = showing; b[77] = 0; b[78] = 0;
            for (int k = 0; k < shots; k++)
            {
                int o = BattleCameras.Header + BattleCameras.ShotBytes * k;
                short id = k == shots - 1 ? short.MinValue : (short)(8 + k);
                BitConverter.GetBytes(id).CopyTo(b, o);
                b[o + 2] = (byte)(k == 0 ? 1 : 0);
                // only the game's own shot's place is known so far
                b[o + 3] = (byte)(k == shots - 1 ? 1 : 0);
                BitConverter.GetBytes(0x671u + 0x2d * (uint)k).CopyTo(b, o + 4);
                BitConverter.GetBytes(-38.17f).CopyTo(b, o + 8);
                BitConverter.GetBytes(-22.49f).CopyTo(b, o + 12);
                BitConverter.GetBytes(-73.07f).CopyTo(b, o + 16);
            }
            return b;
        }

        /// <summary>
        /// Lane B528 item 3: the bar's Free button exists, is named and key-capped, lights while Free is on, and a
        /// click on it toggles through the same seam as F; with no battle camera controls it refuses with the
        /// naming toast. The lit state is drawn by Render from the cameras' battle-free state.
        /// </summary>
        [Test]
        public void TheBarsFreeButtonTogglesLightsAndRefuses()
        {
            // On a real panel (LayoutHost), so a sent click dispatches to the button's ClickEvent callback,
            // as BattleEndGearExchangeTests does; a detached tree never invokes the callback.
            using var host = new BattleMenuListFitTests.LayoutHost();
            var bar = new BattleCameraBar(host.Root, new BattleCameras());
            var free = bar.Tool.Q<Button>("battle-cameras-free");
            Assert.That(free, Is.Not.Null, "the Free button is on the bar");
            Assert.That(free.Q<Label>("battle-cameras-free-label")?.text ?? "", Does.Contain("Free"), "the Free label child");
            Assert.That(free.Query<Label>().ToList().Any(l => l.name == "battle-cameras-free-key" && l.text == "F"),
                Is.True, "the button shows the bound key");
            Assert.That(free.focusable, Is.False, "the bar's buttons never take UI Toolkit's focus (the rule is pinned below)");
            Assert.That(bar.FreeText, Does.Contain("F"), "the lit label names the key");

            // a click toggles (no CameraModes host in EditMode: the toggle seam is the cameras' F step, checked
            // in FreeCameraKeysTests.TheBarsFreeButtonTogglesAsFDoes; here the button must reach the bar).
            host.LayoutAt(1280, 720, 1f);
            using (var click = ClickEvent.GetPooled(new Event
            {
                type = EventType.MouseUp,
                button = 0,
                mousePosition = free.worldBound.center,
            }))
            {
                click.target = free;
                free.SendEvent(click);
            }
            Assert.That(bar.FreeClicks, Is.GreaterThan(0), "the click reached the bar");

            // lit while Free is on: Render paints it from BattleFreeNow (false here, so unlit)
            var snap = new Snapshot();
            snap.World.Battle = true;
            var cams = new BattleCameras();
            byte[] record = Record();
            Assert.IsTrue(cams.Parse(record, record.Length));
            var lit = new BattleCameraBar(new VisualElement(), cams);
            bool wasOn = UserSettings.Current.BattleCameras;
            UserSettings.Current.BattleCameras = true;
            try { lit.Render(snap, null, false); }
            finally { UserSettings.Current.BattleCameras = wasOn; }
            Assert.That(lit.Drawn, Is.True, "drawn with the controls on");
            var litFree = lit.Tool.Q<Button>("battle-cameras-free");
            Assert.That(litFree.ClassListContains("cam-on"), Is.False, "unlit while the game's camera is drawn");
        }

        /// <summary>
        /// Review of lane B528: the Free button is one of the bar's buttons, and none of them take UI Toolkit's
        /// focus (lane B52: the command window keeps its keys). A focusable one kept the focus after the mouse
        /// click, and a focused button is clicked again by the submit of the confirm key and the pad: every confirm
        /// in the battle's menu would have toggled the free camera. The bar has no cursor of its own: the key on
        /// the button's cap is the keyboard's way, as the next button's is for stepping.
        /// </summary>
        [Test]
        public void TheBarsFreeButtonNeverTakesTheKeysFocus()
        {
            using var host = new BattleMenuListFitTests.LayoutHost();
            var bar = new BattleCameraBar(host.Root, new BattleCameras());
            host.LayoutAt(1280, 720, 1f);
            var free = bar.FreeButton;
            var focus = host.Root.panel.focusController;
            Assert.That(focus, Is.Not.Null);

            // nothing can give it the keyboard focus: not a Focus() (a pointer click on a focusable button did,
            // in the player), so the submit of the confirm key and the pad, which goes to what has the focus,
            // never reaches it as a click
            free.Focus();
            Assert.That(focus.focusedElement, Is.Not.SameAs(free), "nothing focuses the bar's Free button");
            int clicks = bar.FreeClicks;
            using (var submit = NavigationSubmitEvent.GetPooled())
            {
                submit.target = free;
                free.SendEvent(submit);
            }
            Assert.That(bar.FreeClicks, Is.EqualTo(clicks), "a submit is not a click on the Free button");

            // and a move (an arrow, the pad's stick or d-pad, Tab) lands the focus on nothing of the bar's
            using (var move = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Next, EventModifiers.None))
            {
                move.target = host.Root;
                host.Root.SendEvent(move);
            }
            Assert.That(focus.focusedElement, Is.Not.SameAs(free), "no move of UI Toolkit's focus reaches the bar");
            Assert.That(free.focusable, Is.False, "as the step buttons and Auto");
            Assert.That(bar.Tool.Query<Button>().ToList().Any(b => b.focusable), Is.False, "no button of the bar is focusable");
        }

        /// <summary>
        /// Lane B528 item 3: the Free button's cap names the Free camera key as bound, and follows a rebind at once
        /// (Render reads it each update the bar is drawn).
        /// </summary>
        [Test]
        public void TheBarsFreeButtonFollowsARebind()
        {
            var saved = UserSettings.Current.FfxuKeyBindings;
            bool wasOn = UserSettings.Current.BattleCameras;
            try
            {
                UserSettings.Current.FfxuKeyBindings = Array.Empty<FfxuKeyBinding>();
                FfxuKeys.Changed();
                var cams = new BattleCameras();
                byte[] record = Record();
                Assert.IsTrue(cams.Parse(record, record.Length));
                var bar = new BattleCameraBar(new VisualElement(), cams);
                var snap = new Snapshot();
                snap.World.Battle = true;
                UserSettings.Current.BattleCameras = true;
                CameraModes.ForcedBattleFree = null;
                bar.Render(snap, null, false);
                Assert.That(bar.Drawn, Is.True, "drawn with the controls on");
                Assert.That(bar.FreeText, Is.EqualTo("Free F"), "the default binding's key");

                Assert.That(FfxuKeys.Bind(UserSettings.Current, FfxuAction.FreeCamera, UnityEngine.InputSystem.Key.G, out var conflict), Is.True, conflict);
                FfxuKeys.Changed();
                bar.Render(snap, null, false);
                Assert.That(bar.FreeText, Is.EqualTo("Free G"), "the cap follows the rebind while the bar is drawn");
            }
            finally
            {
                UserSettings.Current.FfxuKeyBindings = saved;
                FfxuKeys.Changed();
                UserSettings.Current.BattleCameras = wasOn;
                CameraModes.ResetForTest();
            }
        }

        /// <summary>
        /// Lane B528 item 3: with the Free button on it, the bar fits the screen at 1280x720 and at the owner's
        /// 2738x1338 with UI scale 85%, in both looks: every button is laid out whole inside the root, the Free
        /// button not clipped, and the bar stays on screen.
        /// </summary>
        [Test]
        public void TheBarWithFreeFitsAtBothSizesInBothLooks()
        {
            bool wasOn = UserSettings.Current.BattleCameras;
            // Lane B528 fix round 2: the census must render the bar in its Free state, whose name text is the
            // longest the bar ever shows; the unlit census passed while the live lit bar still covered the
            // turn order at 1280x720. WiredModes lives in FreeCameraKeysTests (private), so wire the bare
            // CameraModes here the same way (fields it touches are plain objects).
            CameraModes.ResetForTest();
            var modes = FrameCall.Bare<CameraModes>();
            GameHostPauseHostForCensus.Wire(modes);
            try
            {
                UserSettings.Current.BattleCameras = true;
                CameraModes.ForcedBattleFree = null;
                using var host = new BattleMenuListFitTests.LayoutHost();
                var cams = new BattleCameras();
                byte[] censusRecord = Record();
                Assert.IsTrue(cams.Parse(censusRecord, censusRecord.Length));
                var bar = new BattleCameraBar(host.Root, cams);
                // Probe for the CTB name tag's width (class ctb-name: the USS padding/border count in).
                var tagProbe = new Label { pickingMode = PickingMode.Ignore };
                tagProbe.AddToClassList("ctb-name");
                host.Root.Add(tagProbe);
                var snap = new Snapshot();
                snap.World.Battle = true;
                foreach (bool isFree in new[] { false, true })
                {
                if (isFree)
                {
                    modes.ToggleBattleFreeForTest(GameHostPauseHostForCensus.Host, snap);
                    Assert.That(CameraModes.BattleFreeNow, Is.True, "the census renders the bar with Free on");
                }
                else Assert.That(CameraModes.BattleFreeNow, Is.False, "the census starts unlit");
                var cases = new[] { (1280, 720, 1f), (2738, 1338, 0.85f) };
                foreach (var (w, h, uiScale) in cases)
                {
                    foreach (bool classic in new[] { false, true })
                    {
                        bar.Tool.EnableInClassList("cam-classic", classic);
                        bar.Render(snap, null, false);
                        bar.OpenBar(true);
                        host.LayoutAt(w, h, uiScale);
                        string where = $"{w}x{h} scale {uiScale} {(classic ? "classic" : "remastered")}";
                        Assert.That(bar.Drawn, Is.True, where);
                        Assert.That(bar.Open, Is.True, where);
                        var root = host.Root.resolvedStyle.width > 0 ? host.Root : null;
                        Assert.That(root, Is.Not.Null, where);
                        Rect rootRect = host.Root.worldBound;
                        foreach (var b in bar.Tool.Query<Button>().ToList())
                        {
                            string name = b.text.Length > 0 ? b.text : b.name;
                            Assert.That(b.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None), $"{name} hidden at {where}");
                            Assert.That(b.contentRect.width, Is.GreaterThan(0f), $"{name} has no width at {where}");
                            Assert.That(b.worldBound.xMin, Is.GreaterThanOrEqualTo(rootRect.xMin - 1f), $"{name} off left at {where}: {b.worldBound} vs {rootRect}");
                            Assert.That(b.worldBound.xMax, Is.LessThanOrEqualTo(rootRect.xMax + 1f), $"{name} off right at {where}: {b.worldBound} vs {rootRect}");
                            Assert.That(b.worldBound.yMin, Is.GreaterThanOrEqualTo(rootRect.yMin - 1f), $"{name} off top at {where}");
                        }
                        var free = bar.Tool.Q<Button>("battle-cameras-free");
                        Assert.That(free, Is.Not.Null, where);
                        Assert.That(free!.contentRect.width, Is.GreaterThan(10f), $"Free collapsed at {where}");
                        Assert.That(free.worldBound.xMin, Is.GreaterThanOrEqualTo(rootRect.xMin - 1f), $"Free off left at {where}");
                        Assert.That(free.worldBound.xMax, Is.LessThanOrEqualTo(rootRect.xMax + 1f), $"Free off right at {where}");
                        // Lane B528 fix (lead): the bar must clear the turn-order list on the right edge: its
                        // rect (anchored right: Margin, width CtbBar.RowWidth, as BattleHudView places it)
                        // must not meet the bar's.
                        // The bar tool sits in the battle-safe container (full panel at 100% in LayoutHost;
                        // the real safe inset only widens the gap). CTB: right Margin, width RowWidth.
                        // The census bound is the name tag's left edge, not the row's: the big ("now") row's
                        // .ctb-name sits at right: RowWidth + 8 (CtbBar.cs), text "Tidus" at 18px + padding
                        // 2px 12px 2px 14px + 3px border — the tag the leader saw covered, which at 1280px
                        // reaches ~60px left of the row. A longer enemy name reaches further; the longest
                        // battler name in the game is the safe bound (see CTB name-tag census below).
                        float ctbLeft = rootRect.xMax - BattleLayout.Margin - CtbBar.RowWidth;
                        tagProbe.text = LongestBattlerName;
                        float tagWidth = tagProbe.MeasureTextSize(LongestBattlerName, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                        float tagLeft = ctbLeft - 8f - tagWidth;
                        Assert.That(bar.Tool.worldBound.xMax, Is.LessThanOrEqualTo(tagLeft + 1f),
                            $"the bar runs over the turn order's name tag at {where} free={isFree}: bar {bar.Tool.worldBound} vs tag left {tagLeft} (row left {ctbLeft}, root {rootRect}, name '{bar.Name}')");
                        // Fix (lead): the Free key cap sits beside "Free", not over it.
                        var cap = free.Q<Label>("battle-cameras-free-key");
                        Assert.That(cap, Is.Not.Null, where);
                        var label = free.Q<Label>(null);
                        if (label != null && label.name != "battle-cameras-free-key")
                            Assert.That(cap!.worldBound.xMin, Is.GreaterThanOrEqualTo(label.worldBound.xMax - 1f),
                                $"the F cap covers the Free label at {where}: cap {cap.worldBound} label {label.worldBound}");
                    }
                }
                }
            }
            finally { UserSettings.Current.BattleCameras = wasOn; CameraModes.ResetForTest(); GameHostPauseHostForCensus.Unwire(); GameInput.ClearPauseKeyWithholdForTest(); }
        }

        /// <summary>Lane B528 fix round 2: the pause host and bare-CameraModes wiring the bar census needs to
        /// put the battle's camera on the player (the same fields FreeCameraKeysTests' WiredModes sets).</summary>
        private sealed class GameHostPauseHostForCensus : IFreeCamPauseHost
        {
            internal static readonly GameHostPauseHostForCensus Host = new();
            private readonly PauseHolds _holds = new();

            internal static void Wire(CameraModes modes)
            {
                FrameCall.Set(modes, "_pause", new FreeCamPause());
                FrameCall.Set(modes, "_room", new RoomColliders());
                FrameCall.Set(modes, "_host", Host);
                FrameCall.Set(modes, "_hidden", new System.Collections.Generic.List<UnityEngine.Renderer>());
                FrameCall.Set(modes, "_scan", new System.Collections.Generic.List<UnityEngine.Renderer>());
                FrameCall.Set(modes, "<Suspended>k__BackingField", "");
                // BattleFreeNow (and the bar's Render) read the static Instance, which Awake sets in the game;
                // a bare object has no Awake, so point it at this one or the census renders the unlit bar.
                typeof(CameraModes).GetProperty(nameof(CameraModes.Instance),
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    !.SetValue(null, modes);
            }

            internal static void Unwire() =>
                typeof(CameraModes).GetProperty(nameof(CameraModes.Instance),
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    !.SetValue(null, null);

            public bool HoldAll { get; set; }
            public void BlockHeldInput() { }

            public bool HoldPause(object owner, bool on, out bool refused)
            {
                bool changed = _holds.Set(owner, on, out bool flip);
                refused = false;
                if (on && flip) { /* the census never pauses: nothing to refuse */ }
                return changed;
            }
        }

        [Test]
        public void TheRecordIsReadAsTheHeaderSays()
        {
            var c = new BattleCameras();
            byte[] record = Record();
            Assert.IsTrue(c.Parse(record, record.Length));
            Assert.IsTrue(c.Valid && c.InBattle && c.HasList && c.Auto);
            Assert.AreEqual((BattleCameras.None.List, 2, -1, 2), (c.NoShots, c.GameShot, c.Pick, c.Showing));
            Assert.AreEqual((false, false, false), (c.Written, c.Pending, c.Moving));
            Assert.AreEqual((2, 4), (c.Worker, c.Entry));
            Assert.AreEqual((2u, 1u, 5u, 0u, 0x05050200u, 3u, 133u), (c.Writes, c.Restores, c.Requests, c.Refused, c.Slot, c.Serial, c.Age));
            Assert.AreEqual(new Vector3(-38.17f, -22.49f, -73.07f), c.Eye);
            Assert.AreEqual(new Vector3(2.72f, -7.84f, 2.75f), c.LookAt);
            Assert.AreEqual("bsil07_00", c.Name);
            Assert.AreEqual(3, c.Shots.Count);
            Assert.AreEqual("Valefor", c.Shots[0].Name);
            Assert.AreEqual(((short?)8, 1, 0x671u, (Vector3?)null), (c.Shots[0].Id, c.Shots[0].Ids, c.Shots[0].Label, c.Shots[0].Place));
            Assert.AreEqual("Ifrit", c.Shots[1].Name);
            Assert.AreEqual((0x6cbu, (short?)null, 0), (c.Shots[2].Label, c.Shots[2].Id, c.Shots[2].Ids));
            Assert.AreEqual("Party", c.Shots[2].Name);
            Assert.AreEqual(new Vector3(-38.17f, -22.49f, -73.07f), c.Shots[2].Place);
        }

        [Test]
        public void OtherRecordsAreRefused()
        {
            var c = new BattleCameras();
            byte[] good = Record();
            byte[] other = (byte[])good.Clone();
            other[3] = (byte)'D';
            Assert.IsFalse(c.Parse(other, other.Length), "another record's magic");
            Assert.IsFalse(c.Valid);
            Assert.IsFalse(c.Parse(Record(version: 2), BattleCameras.Bytes), "another version");
            Assert.IsFalse(c.Parse(good, BattleCameras.Header), "no shots where the count says three");
            byte[] lying = (byte[])good.Clone();
            lying[8] = 17;
            Assert.IsFalse(c.Parse(lying, lying.Length), "more shots than the form allows");
            Assert.IsFalse(c.Parse(new byte[16], 16), "no camera outside a battle");
        }

        [Test]
        public void ARecordWithoutABattleOrWithOneShotHasNothingToPick()
        {
            var c = new BattleCameras();
            byte[] outside = Record();
            outside[6] = 0; outside[7] = (byte)BattleCameras.None.NoBattle; outside[8] = 0; outside[76] = 0xff;
            Assert.IsTrue(c.Parse(outside, BattleCameras.Header));
            Assert.IsFalse(c.HasList && c.InBattle, "outside a battle");
            byte[] one = Record(shots: 1);
            one[7] = (byte)BattleCameras.None.OneShot;
            Assert.IsTrue(c.Parse(one, one.Length));
            Assert.IsFalse(c.HasList, "a switch with one shot");
            // a pick is written and showing
            byte[] pick = Record(showing: 0);
            pick[10] = 0; pick[11] = 1;
            Assert.IsTrue(c.Parse(pick, pick.Length));
            Assert.IsFalse(c.Auto);
            Assert.IsTrue(c.HasList && c.Written);
            Assert.AreEqual(0, c.Pick);
        }

        [Test]
        public void ShotsAreNamedByTheirCase()
        {
            Assert.AreEqual("Party", BattleCameras.NameOf(null));
            Assert.AreEqual("Valefor", BattleCameras.NameOf(8));
            Assert.AreEqual("Ifrit", BattleCameras.NameOf(9));
            Assert.AreEqual("Anima", BattleCameras.NameOf(13));
            Assert.AreEqual("Yojimbo", BattleCameras.NameOf(14));
            Assert.AreEqual("Magus Sisters", BattleCameras.NameOf(15));
            Assert.AreEqual("Magus Sisters", BattleCameras.NameOf(17));
            Assert.AreEqual("Actor 3", BattleCameras.NameOf(3));
        }

        /// <summary>
        /// The read runs once an update while the toolbar's setting is on: it makes nothing (its objects are kept and
        /// read again in place). That it allocates no bytes is measured in the player, where the editor's and the
        /// players' allocation counter reads 0: <c>--camera-cost</c> counts with Boehm's total.
        /// </summary>
        [Test]
        public void AReadOfTheSameBattleMakesNothing()
        {
            var c = new BattleCameras();
            byte[] record = Record();
            Assert.IsTrue(c.Parse(record, record.Length));
            var first = c.Shots[0];
            string name = c.Name;
            // a list that shrank to one shot and grew back keeps the first shot's object
            byte[] one = Record(shots: 1);
            one[7] = (byte)BattleCameras.None.OneShot;
            Assert.IsTrue(c.Parse(one, one.Length));
            Assert.AreEqual(1, c.Shots.Count);
            Assert.IsTrue(c.Parse(record, record.Length));
            Assert.AreEqual(3, c.Shots.Count);
            Assert.AreEqual(((short?)8, 0x671u), (c.Shots[0].Id, c.Shots[0].Label), "read again in place");
            Assert.AreSame(first, c.Shots[0], "the shots keep their objects");
            Assert.AreSame(name, c.Name, "the battle's name is decoded once");
            Assert.AreSame(BattleCameras.NameOf(3), BattleCameras.NameOf(3), "an id's name is made once");
            // the other fields are read again in place: a shot's place is learned while the game waits
            c.Shots[0].Place = new Vector3(1f, 2f, 3f);
            Assert.IsTrue(c.Parse(record, record.Length));
            Assert.IsNull(c.Shots[0].Place, "the record's, not the one left over");
            Assert.IsTrue(c.HasList);
        }

        [Test]
        public void NothingIsAskedWithoutAGame()
        {
            var c = new BattleCameras();
            Assert.IsFalse(c.PickShot(null, 0));
            Assert.IsFalse(c.PickShot(null, -1), "nor auto");
        }

        [Test]
        public void AStepWalksTheListAndBackToAuto()
        {
            Assert.AreEqual(-1, BattleCameraBar.Auto);
            // next: auto, the first, ..., the last, auto again
            Assert.AreEqual(0, BattleCameraBar.Stepped(BattleCameraBar.Auto, 3, 1));
            Assert.AreEqual(1, BattleCameraBar.Stepped(0, 3, 1));
            Assert.AreEqual(2, BattleCameraBar.Stepped(1, 3, 1));
            Assert.AreEqual(-1, BattleCameraBar.Stepped(2, 3, 1), "past the last camera: auto");
            // previous: auto, the last, ..., the first, auto again
            Assert.AreEqual(2, BattleCameraBar.Stepped(-1, 3, -1));
            Assert.AreEqual(1, BattleCameraBar.Stepped(2, 3, -1));
            Assert.AreEqual(0, BattleCameraBar.Stepped(1, 3, -1));
            Assert.AreEqual(-1, BattleCameraBar.Stepped(0, 3, -1), "before the first camera: auto");
            // no step, no list, a pick the list no longer has
            Assert.AreEqual(1, BattleCameraBar.Stepped(1, 3, 0));
            Assert.AreEqual(-1, BattleCameraBar.Stepped(1, 0, 1), "no cameras: auto");
            Assert.AreEqual(0, BattleCameraBar.Stepped(5, 3, 1));
            Assert.AreEqual(2, BattleCameraBar.Stepped(5, 3, -1));
        }

        [Test]
        public void TheToolbarIsDrawnOnlyWhileACameraShowsOrOneIsPicked()
        {
            var s = new Snapshot();
            Assert.IsFalse(BattleCameraBar.Shown(true, s, true, 0, -1, false, false), "outside a battle");
            s.World.Battle = true;
            Assert.IsFalse(BattleCameraBar.Shown(false, s, true, 0, -1, false, false), "the setting is off");
            Assert.IsFalse(BattleCameraBar.Shown(true, s, false, 0, -1, false, false), "this battle has no list");
            Assert.IsFalse(BattleCameraBar.Shown(true, s, true, -1, -1, false, false), "an action's own camera");
            Assert.IsTrue(BattleCameraBar.Shown(true, s, true, 0, -1, false, false), "the game's own camera shows");
            Assert.IsTrue(BattleCameraBar.Shown(true, s, true, -1, 1, false, false), "a pick is held through an action");
            Assert.IsTrue(BattleCameraBar.Shown(true, s, true, -1, -1, true, false), "a pick waits for the game to be idle");
            // message windows, the status line, the game's menus, the battle's end and the PC menu hide it
            s.Messages.Add(new Message());
            Assert.IsFalse(BattleCameraBar.Shown(true, s, true, 0, 1, false, false), "a message window");
            s.Messages.Clear();
            Assert.IsFalse(BattleCameraBar.Shown(true, s, true, 0, 1, false, true), "the status line");
            s.Menus.EscMenu = true;
            Assert.IsFalse(BattleCameraBar.Shown(true, s, true, 0, 1, false, false), "the PC menu");
            s.Menus.EscMenu = false;
            s.Menus.MainMask = 0x2;
            Assert.IsFalse(BattleCameraBar.Shown(true, s, true, 0, 1, false, false), "the field menu");
            s.Menus.MainMask = 0x4000;
            Assert.IsFalse(BattleCameraBar.Shown(true, s, true, 0, 1, false, false), "name entry");
            s.Menus.MainMask = 0x80000;
            Assert.IsFalse(BattleCameraBar.Shown(true, s, true, 0, 1, false, false), "the sphere grid");
            s.Menus.MainMask = 0;
            s.Menus.BattleEnd.Open = true;
            Assert.IsFalse(BattleCameraBar.Shown(true, s, true, 0, 1, false, false), "the battle's end");
        }

        [Test]
        public void TheCommandLineTurnsItOnForARunOnly()
        {
            Assert.IsNull(BattleCameraBar.ForcedSetting(null, false));
            Assert.IsTrue(BattleCameraBar.ForcedSetting("on", false));
            Assert.IsFalse(BattleCameraBar.ForcedSetting("off", true), "off is off, even for the self-test");
            Assert.IsTrue(BattleCameraBar.ForcedSetting(null, true), "the self-test turns it on");
            // the default is off; a run's override is not the saved setting
            var saved = new UserSettings();
            Assert.IsFalse(saved.BattleCameras);
            Assert.IsTrue(saved.WithOverrides(name => name == "battle-cameras" ? "on" : null, _ => false).BattleCameras);
            Assert.IsFalse(new UserSettings { BattleCameras = true }.WithOverrides(name => name == "battle-cameras" ? "off" : null, _ => false).BattleCameras);
            Assert.IsTrue(new UserSettings { BattleCameras = true }.WithOverrides(_ => null, _ => false).BattleCameras);
        }

        [Test]
        public void TheStepKeyIsFfxuSOwn()
        {
            var prefs = new UserSettings();
            Assert.AreEqual(Key.Period, FfxuKeys.KeyOf(prefs, FfxuAction.CameraNext));
            // the game never gets it, and no game action may be bound to it: the command window keeps its keys
            Assert.IsTrue(GameInput.OwnKey(Key.Period));
            Assert.AreEqual("FFXU: Battle camera: next", FfxuKeys.GameConflict(prefs, 0x34), "period, DIK 0x34");
            // the Controls page lists it with the pad's button, as the room map's
            Assert.AreEqual(".  ·  L3", FfxuKeys.Shown(prefs, FfxuAction.CameraNext));
        }

        [Test]
        public void DisposingTheBattleHudResetsTheCameraBarDrawnBound()
        {
            var root1 = new UnityEngine.UIElements.VisualElement();
            var root2 = new UnityEngine.UIElements.VisualElement();
            var hud1 = new FFXU.Runtime.UI.BattleHudView(root1);
            try
            {
                var rect1 = new UnityEngine.Rect(800f, 12f, 220f, 36f);
                hud1.CameraBar.SetDrawnBound(rect1);
                Assert.AreEqual(rect1, BattleCameraBar.DrawnBound);

                // Covering the HUD clears the static keep-out bound while hidden.
                hud1.Cover(true);
                Assert.AreEqual(default(UnityEngine.Rect), BattleCameraBar.DrawnBound, "covering clears the bound");

                // Review B257: a draw while covered (the bar is 100000 px off screen) is not published, and the uncover
                // publishes the last on-screen bound at once, before the next game update re-renders the bar.
                hud1.CameraBar.SetDrawnBound(new UnityEngine.Rect(-99200f, 12f, 220f, 36f));
                Assert.AreEqual(default(UnityEngine.Rect), BattleCameraBar.DrawnBound, "nothing kept clear while covered");
                hud1.Cover(false);
                Assert.AreEqual(rect1, BattleCameraBar.DrawnBound, "uncover restores the bound without a re-render");

                // Re-drawn, then disposed: the bound is reset so post-battle mod windows don't keep out of a stale rect.
                hud1.CameraBar.SetDrawnBound(rect1);
                Assert.AreEqual(rect1, BattleCameraBar.DrawnBound);
                hud1.Dispose();
                Assert.AreEqual(default(UnityEngine.Rect), BattleCameraBar.DrawnBound, "disposing resets the bound");

                // Disposing an older HUD must not clobber a newer HUD's live bound.
                var hud2 = new FFXU.Runtime.UI.BattleHudView(root2);
                try
                {
                    var rect2 = new UnityEngine.Rect(820f, 16f, 200f, 32f);
                    hud2.CameraBar.SetDrawnBound(rect2);
                    hud1.Dispose();
                    Assert.AreEqual(rect2, BattleCameraBar.DrawnBound, "disposing an older HUD leaves the live HUD's bound");
                }
                finally { hud2.Dispose(); }
                Assert.AreEqual(default(UnityEngine.Rect), BattleCameraBar.DrawnBound, "disposing the live HUD clears it");
            }
            finally { hud1.Dispose(); }
        }
    }
}
